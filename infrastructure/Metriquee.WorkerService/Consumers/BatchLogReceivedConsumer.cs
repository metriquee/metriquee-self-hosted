using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Elastic.Clients.Elasticsearch;
using Metriquee.Shared.Apps;
using Metriquee.Shared.Contracts;
using Metriquee.Shared.Exceptions;
using Metriquee.Shared.Retention;
using Metriquee.Shared.Rollups;
using Metriquee.WorkerService.Alerting;
using Metriquee.WorkerService.Configuration;
using Metriquee.WorkerService.Diagnostics;
using Metriquee.WorkerService.Documents;
using Metriquee.WorkerService.Search;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Consumers;

public sealed class BatchLogReceivedConsumer(
    IMongoDatabase database,
    ElasticsearchClient elasticClient,
    AlertDetector alertDetector,
    RegisteredAppStore registry,
    WorkerStats stats,
    ILogger<BatchLogReceivedConsumer> logger)
{
    private const string HttpEventsCollection = TelemetryCollections.HttpEvents;
    private const string HttpBodiesCollection = TelemetryCollections.HttpBodies;
    private const string ExceptionEventsCollection = TelemetryCollections.ExceptionEvents;
    private const string ExceptionIssuesCollection = TelemetryCollections.ExceptionIssues;
    private const string MetricsEventsCollection = TelemetryCollections.MetricsEvents;
    private const string HealthEventsCollection = TelemetryCollections.HealthEvents;
    private const string SdkDropsCollection = TelemetryCollections.SdkDrops;
    private const string LogEventsCollection = TelemetryCollections.LogEvents;
    private const string SpansCollection = TelemetryCollections.Spans;

    // Text a log entry contributes to full-text search: message, properties and the exception, capped.
    private const int MaxLogSearchText = 16 * 1024;

    // Hard cap on a stored body, matching the SDK's MaxBodyBytes ceiling. Enforced here as well so a
    // misconfigured or foreign client cannot store more.
    private const int MaxStoredBodyBytes = 128 * 1024;

    // Every event gets a stable _id (see EventId): the SDK's own event GUID when it sends one, so a batch
    // the SDK resends after a timeout maps to the same documents, else (older SDKs) the RabbitMQ message id
    // plus the event's position, which is stable across redeliveries of one message. Writes insert only
    // documents that are not stored yet (an existing one is left as it is), and Elasticsearch "create"
    // answers 409 for a document already there, so processing a batch twice stores everything once.
    // True when the batch was stored, false when it was skipped (its app is deleted or being deleted).
    public async Task<bool> ProcessAsync(BatchLogReceived batch, string messageKey, CancellationToken ct)
    {
        var appId = batch.AppId;
        // Per batch, so Debug: at Information they would fill the console and system_logs under load.
        logger.LogDebug(
            "Processing batch from app {AppId}: {Http} http, {Exception} exception, {Metrics} metrics, {Health} health, {Logs} log, {Spans} span",
            appId,
            batch.HttpEvents.Count,
            batch.ExceptionEvents.Count,
            batch.MetricsEvents.Count,
            batch.HealthEvents.Count,
            batch.LogEvents.Count,
            batch.Spans.Count);

        // The batch is stored under the app's retention. A batch of an app that is deleted or being deleted
        // (its batches were still queued) is dropped, or it would outlive the deletion.
        var app = registry.ByAppId(appId);
        if (app is null)
        {
            await registry.RefreshAsync(ct);
            app = registry.ByAppId(appId);
        }

        if (app is null || app.IsDeleting)
        {
            logger.LogWarning("Batch from app {AppId} skipped: the app is deleted or being deleted", appId);
            return false;
        }

        var retention = app.Retention;
        var tags = new ResourceTags(batch.Environment, batch.Release, batch.Host, retention, app.IncludeBodiesInSearch);

        // The kinds are stored side by side, each kind's search documents while its Mongo documents are
        // written. A failure in any of them fails the batch, which is then redelivered (writes are idempotent).
        var search = new SearchWrites(docs => IndexSearchDocuments(docs, ct));
        var http = batch.HttpEvents.Count > 0
            ? ProcessHttpEvents(appId, tags, messageKey, batch.HttpEvents, search, ct)
            : Task.CompletedTask;
        var exceptions = batch.ExceptionEvents.Count > 0
            ? ProcessExceptionEvents(appId, tags, batch.Sdk?.Language, messageKey, batch.ExceptionEvents, search, ct)
            : Task.FromResult(new List<IssueTransition>());
        var metrics = batch.MetricsEvents.Count > 0
            ? ProcessMetricsEvents(appId, tags, messageKey, batch.MetricsEvents, ct)
            : Task.CompletedTask;
        var health = batch.HealthEvents.Count > 0
            ? ProcessHealthEvents(appId, tags, messageKey, batch.HealthEvents, search, ct)
            : Task.FromResult(new List<HealthSignal>());
        var logs = batch.LogEvents.Count > 0
            ? ProcessLogEvents(appId, tags, messageKey, batch.LogEvents, search, ct)
            : Task.CompletedTask;
        var spans = batch.Spans.Count > 0
            ? ProcessSpans(appId, tags, batch.Spans, ct)
            : Task.CompletedTask;
        var drops = batch.DroppedEvents is > 0
            ? RecordDroppedEvents(batch, messageKey, retention, ct)
            : Task.CompletedTask;
        try
        {
            await Task.WhenAll(http, exceptions, metrics, health, logs, spans, drops);
        }
        finally
        {
            // Also after a failed Mongo write: no indexing is left running unobserved.
            await search.CompleteAsync();
        }

        var issueTransitions = await exceptions;
        var healthSignals = await health;

        // Inline (event-driven) alert detection runs after persistence so a fired alert always corresponds to
        // stored data. Best-effort: alerting must never fail or re-drive an already-persisted batch.
        try
        {
            await alertDetector.EmitIssueAlertsAsync(appId, tags.Environment, issueTransitions, ct);
            await alertDetector.EmitHealthAlertsAsync(appId, tags.Environment, healthSignals, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Alert detection failed for batch from app {AppId}; telemetry already persisted",
                appId);
        }

        logger.LogDebug("Batch from app {AppId} processed successfully", appId);
        return true;
    }

    private async Task ProcessHttpEvents(string appId, ResourceTags tags, string messageKey,
        List<HttpEventDto> events, SearchWrites search, CancellationToken ct)
    {
        var searchDocs = new List<LogSearchDocument>();
        var documents = new List<HttpEventDocument>();
        var bodies = new List<HttpBodyDocument>();

        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i] with
            {
                RequestBody = TruncateToUtf8Bytes(events[i].RequestBody, MaxStoredBodyBytes),
                ResponseBody = TruncateToUtf8Bytes(events[i].ResponseBody, MaxStoredBodyBytes)
            };
            var docId = EventId(appId, messageKey, "http", i, e.Id);
            var user = EventContext.User(e.User);
            var eventTags = EventContext.Tags(e.Tags);
            var context = EventContext.SearchText(user, eventTags);

            // Bodies live in their own collection under the event's _id, so list queries on
            // http_events never load them; the detail view reads them by id.
            if (e.RequestBody is not null || e.ResponseBody is not null)
                bodies.Add(new HttpBodyDocument
                {
                    Id = docId,
                    AppId = appId,
                    ExpireAt = tags.Retention.ExpireAt(RetentionKind.Http, e.Timestamp),
                    Timestamp = e.Timestamp,
                    Request = e.RequestBody,
                    Response = e.ResponseBody
                });

            documents.Add(new HttpEventDocument
            {
                Id = docId,
                AppId = appId,
                ExpireAt = tags.Retention.ExpireAt(RetentionKind.Http, e.Timestamp),
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                Path = e.Path,
                Route = Routes.Of(e.Route, e.Path),
                Method = e.Method,
                StatusCode = e.StatusCode,
                DurationMs = e.DurationMs,
                Headers = new Dictionary<string, string?[]>(e.Headers),
                RequestSizeBytes = e.RequestSizeBytes,
                ResponseSizeBytes = e.ResponseSizeBytes,
                RequestBodyStatus = KnownStatus(e.RequestBodyStatus),
                ResponseBodyStatus = KnownStatus(e.ResponseBodyStatus),
                RequestContentType = Short(e.RequestContentType),
                ResponseContentType = Short(e.ResponseContentType),
                TraceId = e.TraceId,
                User = user,
                Tags = eventTags,
                Weight = EventContext.Weight(e.SampleRate)
            });

            var headersNormalized =
                string.Join(" ", e.Headers.Select(x => $"{x.Key}:{string.Join(",", x.Value)}").ToList());
            searchDocs.Add(new LogSearchDocument
            {
                Id = docId.ToString(),
                AppId = appId,
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                EventType = "http",
                TraceId = e.TraceId,
                Path = e.Path,
                Method = e.Method,
                StatusCode = e.StatusCode,
                DurationMs = e.DurationMs,
                // Bodies go to the search index only while the app allows it; they are stored in http_bodies either way.
                SearchText = tags.IncludeBodiesInSearch
                    ? $"{context} headers: {headersNormalized} request: {e.RequestBody} response: {e.ResponseBody}"
                    : $"{context} headers: {headersNormalized}"
            });
        }

        search.Start(searchDocs); // indexed while the Mongo writes below run
        await Task.WhenAll(
            InsertNewAsync(HttpBodiesCollection, bodies, d => d.Id, ct),
            InsertNewAsync(HttpEventsCollection, documents, d => d.Id, ct));
        await RollUpAsync(appId, tags, documents, ct);
    }

    // Adds requests not counted before to the minute and hour rollups. Like the issue counts, a redelivered
    // or resent batch (also one processed at the same time elsewhere) finds its requests claimed and adds nothing.
    private async Task RollUpAsync(string appId, ResourceTags tags, List<HttpEventDocument> documents,
        CancellationToken ct)
    {
        if (documents.Count == 0) return;
        var claimed = await ClaimAsync(HttpEventsCollection, nameof(HttpEventDocument.RolledUp),
            documents.Select(d => d.Id), ct);
        if (claimed.Count == 0) return;

        var (minute, hour) = HttpRollups.Upserts(appId,
            documents.Where(d => claimed.Contains(d.Id)).Select(d => new RollupInput(d.Environment, d.Release,
                d.Route, d.Method, d.StatusCode, d.Timestamp.UtcDateTime, d.DurationMs, d.ResponseSizeBytes,
                d.Weight ?? 1)),
            tags.Retention);
        try
        {
            var unordered = new BulkWriteOptions { IsOrdered = false };
            var started = Stopwatch.GetTimestamp();
            await Task.WhenAll(
                database.GetCollection<BsonDocument>(HttpRollups.Minute).BulkWriteAsync(minute, unordered, ct),
                database.GetCollection<BsonDocument>(HttpRollups.Hour).BulkWriteAsync(hour, unordered, ct));
            stats.MongoWrite("http_rollups", started);
        }
        catch
        {
            // Counted in neither or one of them: the redelivery counts these again. A partial write can count
            // a request twice in one rollup, which is better than never.
            await ReleaseAsync(HttpEventsCollection, nameof(HttpEventDocument.RolledUp), claimed);
            throw;
        }
    }

    /// <summary>
    ///     Sets <paramref name="flag" /> on the documents that do not have it yet and returns their ids. Each
    ///     document is updated atomically, so of several processings of one batch at the same time exactly one
    ///     claims a document: it is the one whose claim id (<c>{flag}By</c>) the document carries.
    /// </summary>
    private async Task<HashSet<ObjectId>> ClaimAsync(string collectionName, string flag, IEnumerable<ObjectId> ids,
        CancellationToken ct)
    {
        var claim = ObjectId.GenerateNewId();
        var collection = database.GetCollection<BsonDocument>(collectionName);
        var inIds = new BsonDocument("$in", new BsonArray(ids));
        await collection.UpdateManyAsync(
            new BsonDocument { { "_id", inIds }, { flag, new BsonDocument("$ne", true) } },
            new BsonDocument("$set", new BsonDocument { { flag, true }, { flag + "By", claim } }),
            cancellationToken: ct);
        var claimed = await collection
            .Find(new BsonDocument { { "_id", inIds }, { flag + "By", claim } })
            .Project(new BsonDocument("_id", 1))
            .ToListAsync(ct);
        return claimed.Select(d => d["_id"].AsObjectId).ToHashSet();
    }

    /// <summary>Gives claimed documents back after the counting failed, so the batch's redelivery counts them.</summary>
    private async Task ReleaseAsync(string collectionName, string flag, IEnumerable<ObjectId> ids)
    {
        try
        {
            await database.GetCollection<BsonDocument>(collectionName).UpdateManyAsync(
                new BsonDocument("_id", new BsonDocument("$in", new BsonArray(ids))),
                new BsonDocument { { "$set", new BsonDocument(flag, false) }, { "$unset", new BsonDocument(flag + "By", "") } });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not release {Count} claimed {Collection} document(s)", ids.Count(),
                collectionName);
        }
    }

    private async Task<List<IssueTransition>> ProcessExceptionEvents(string appId, ResourceTags tags,
        string? language, string messageKey, List<ExceptionEventDto> events, SearchWrites search, CancellationToken ct)
    {
        var searchDocs = new List<LogSearchDocument>();
        var documents = events.Select((e, i) =>
        {
            var docId = EventId(appId, messageKey, "exception", i, e.Id);
            var issueKey = IssueKey.Compute(appId, e.Type, e.Message, e.StackTrace, language);
            var user = EventContext.User(e.User);
            var eventTags = EventContext.Tags(e.Tags);

            searchDocs.Add(new LogSearchDocument
            {
                Id = docId.ToString(),
                AppId = appId,
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                EventType = "exception",
                TraceId = e.TraceId,
                Path = e.Path,
                Method = e.Method,
                ExceptionType = e.Type,
                ExceptionMessage = e.Message,
                SearchText = $"{e.Type} {e.Message} {EventContext.SearchText(user, eventTags)}"
            });

            return new ExceptionEventDocument
            {
                Id = docId,
                AppId = appId,
                ExpireAt = tags.Retention.ExpireAt(RetentionKind.Exceptions, e.Timestamp),
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                Type = e.Type,
                Message = e.Message,
                StackTrace = e.StackTrace,
                InnerException = MapInnerException(e.InnerException),
                TraceId = e.TraceId,
                Path = e.Path,
                Route = e.Path is null ? null : Routes.Of(e.Route, e.Path),
                Method = e.Method,
                User = user,
                Tags = eventTags,
                Handled = e.Handled,
                IssueKey = issueKey
            };
        }).ToList();

        search.Start(searchDocs); // indexed while the Mongo writes below run
        await InsertNewAsync(ExceptionEventsCollection, documents, d => d.Id, ct);

        // Only occurrences not yet added to their issue count: a redelivered or resent batch, even one
        // processed at the same time by another worker, must not count (or alert on) the same exception twice.
        var claimed = await ClaimAsync(ExceptionEventsCollection, nameof(ExceptionEventDocument.IssueCounted),
            documents.Select(d => d.Id), ct);
        if (claimed.Count == 0) return [];

        List<IssueTransition> transitions;
        try
        {
            transitions = await UpsertIssues(appId, tags, documents.Where(d => claimed.Contains(d.Id)).ToList(), ct);
        }
        catch
        {
            await ReleaseAsync(ExceptionEventsCollection, nameof(ExceptionEventDocument.IssueCounted), claimed);
            throw;
        }

        return transitions;
    }

    // Maintains the persistent exception_issues row per issue key (see ExceptionFingerprint): adds the new
    // occurrences to Count, keeps the latest occurrence's message,
    // widens FirstSeen / LastSeen, and flips a *resolved* issue back to *regressed* when it recurs. The
    // pipeline adds to Count, so it is not idempotent by itself: the caller passes only occurrences not
    // counted before. Release and environment are batch-level constants in the agent, so every event here
    // shares one Release.
    private async Task<List<IssueTransition>> UpsertIssues(string appId, ResourceTags tags,
        List<ExceptionEventDocument> events, CancellationToken ct)
    {
        var groups = events
            .GroupBy(e => e.IssueKey!)
            .Select(g => new
            {
                IssueKey = g.Key,
                g.MaxBy(e => e.Timestamp)!.Type,
                g.MaxBy(e => e.Timestamp)!.Message,
                Count = (long)g.Count(),
                FirstTs = new BsonDateTime(g.Min(e => e.Timestamp).UtcDateTime),
                LastTs = new BsonDateTime(g.Max(e => e.Timestamp).UtcDateTime)
            });

        var collection = database.GetCollection<BsonDocument>(ExceptionIssuesCollection);
        var now = new BsonDateTime(DateTime.UtcNow);
        BsonValue release = tags.Release is null ? BsonNull.Value : tags.Release;
        var epoch = new BsonDateTime(0L); // floor for a missing ResolvedAt in the regression comparison
        BsonValue issueExpireAt = tags.Retention.ExceptionDays is { } exceptionDays
            ? new BsonDocument("$dateAdd", new BsonDocument
            {
                { "startDate", "$LastSeen" }, { "unit", "day" }, { "amount", exceptionDays }
            })
            : "$$REMOVE";
        var transitions = new List<IssueTransition>();

        foreach (var g in groups)
        {
            var issueKey = g.IssueKey;

            // A resolved issue regresses when it recurs in a different release than it was resolved in,
            // when it was resolved without a release, or when the new occurrence post-dates the fix.
            var regressed = new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$Status", "open" }), "resolved" }),
                new BsonDocument("$or", new BsonArray
                {
                    new BsonDocument("$eq", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$ResolvedInRelease", BsonNull.Value }), BsonNull.Value }),
                    new BsonDocument("$ne", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$ResolvedInRelease", BsonNull.Value }), release }),
                    new BsonDocument("$gt", new BsonArray { g.LastTs, new BsonDocument("$ifNull", new BsonArray { "$ResolvedAt", epoch }) })
                })
            });

            var pipeline = new BsonDocument[]
            {
                new("$set", new BsonDocument
                {
                    { "AppId", appId },
                    { "Type", g.Type },
                    // The latest occurrence's message: messages may differ within an issue (ids, values).
                    { "Message", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$gte", new BsonArray { g.LastTs, new BsonDocument("$ifNull", new BsonArray { "$LastSeen", epoch }) }),
                        g.Message, "$Message"
                    }) },
                    { "FirstSeen", new BsonDocument("$min", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$FirstSeen", g.FirstTs }), g.FirstTs }) },
                    { "LastSeen", new BsonDocument("$max", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$LastSeen", g.LastTs }), g.LastTs }) },
                    { "Count", new BsonDocument("$add", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$Count", 0L }), g.Count }) },
                    { "Status", new BsonDocument("$ifNull", new BsonArray { "$Status", "open" }) },
                    { "UpdatedAt", now },
                    { "_regress", regressed }
                }),
                new("$set", new BsonDocument
                {
                    // An issue lives as long as its latest occurrence.
                    { TelemetryCollections.ExpireAtField, issueExpireAt },
                    { "Status", new BsonDocument("$cond", new BsonArray { "$_regress", "regressed", "$Status" }) },
                    { "RegressedAt", new BsonDocument("$cond", new BsonArray { "$_regress", now, "$RegressedAt" }) },
                    { "RegressedInRelease", new BsonDocument("$cond", new BsonArray { "$_regress", release, "$RegressedInRelease" }) }
                }),
                new("$unset", "_regress")
            };

            // FindOneAndUpdate (not UpdateOne) so we get the pre-image: a null before-image means this was a
            // fresh insert (a *new* issue); a before-image with Status == resolved that satisfies the same
            // regression rule the pipeline applied means it just flipped to *regressed*. These two transitions
            // are what the event-driven alert rules subscribe to.
            var update = new PipelineUpdateDefinition<BsonDocument>(pipeline);
            var before = await collection.FindOneAndUpdateAsync(new BsonDocument("_id", issueKey), update,
                new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.Before },
                ct);

            if (before is null)
            {
                transitions.Add(new IssueTransition(issueKey, g.Type, g.Message, IssueTransitionKind.New));
            }
            else if (before.GetValue("Status", "open").AsString == "resolved")
            {
                var prevRelease = before.TryGetValue("ResolvedInRelease", out var rv) && !rv.IsBsonNull
                    ? rv.AsString
                    : null;
                DateTime? prevResolvedAt = before.TryGetValue("ResolvedAt", out var ra) && ra.IsBsonDateTime
                    ? ra.ToUniversalTime()
                    : null;

                if (IssueRegression.ShouldRegress(prevRelease, prevResolvedAt, tags.Release, g.LastTs.ToUniversalTime()))
                    transitions.Add(new IssueTransition(issueKey, g.Type, g.Message, IssueTransitionKind.Regressed));
            }
        }

        return transitions;
    }

    // Metrics are numbers to chart, not text to find: they are not written to the search index.
    private async Task ProcessMetricsEvents(string appId, ResourceTags tags, string messageKey,
        List<MetricsEventDto> events, CancellationToken ct)
    {
        var documents = events.Select((e, i) =>
        {
            var docId = EventId(appId, messageKey, "metrics", i, e.Id);
            return new MetricsEventDocument
            {
                Id = docId,
                AppId = appId,
                ExpireAt = tags.Retention.ExpireAt(RetentionKind.Metrics, e.Timestamp),
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                CpuProcessPercent = e.CpuProcessPercent,
                WorkingSetBytes = e.WorkingSetBytes,
                ManagedHeapBytes = e.ManagedHeapBytes,
                Gen0Collections = e.Gen0Collections,
                Gen1Collections = e.Gen1Collections,
                Gen2Collections = e.Gen2Collections,
                ThreadPoolAvailableWorkerThreads = e.ThreadPoolAvailableWorkerThreads,
                ThreadPoolAvailableIoThreads = e.ThreadPoolAvailableIoThreads,
                ThreadPoolMaxWorkerThreads = e.ThreadPoolMaxWorkerThreads,
                ThreadPoolMaxIoThreads = e.ThreadPoolMaxIoThreads,
                EventLoopDelayMs = e.EventLoopDelayMs,
                EventLoopDelayP99Ms = e.EventLoopDelayP99Ms,
                RequestsPerSecond = e.RequestsPerSecond
            };
        }).ToList();

        await InsertNewAsync(MetricsEventsCollection, documents, d => d.Id, ct);
    }

    // Health is reported every few seconds and is nearly always the same: only a report whose status (or one of
    // its checks' status) differs from the one before it, for the same category, environment and host, goes
    // to the search index. "The one before" is the stored report older than the batch, so processing the
    // batch again picks the same reports.
    private async Task<List<HealthSignal>> ProcessHealthEvents(string appId, ResourceTags tags, string messageKey,
        List<HealthEventDto> events, SearchWrites search, CancellationToken ct)
    {
        var changed = await HealthChangesAsync(appId, tags, events, ct);
        var searchDocs = new List<LogSearchDocument>();
        var documents = events.Select((e, i) =>
        {
            var docId = EventId(appId, messageKey, "health", i, e.Id);

            if (changed.Contains(i))
                searchDocs.Add(new LogSearchDocument
                {
                    Id = docId.ToString(),
                    AppId = appId,
                    Environment = tags.Environment,
                    Release = tags.Release,
                    Host = tags.Host,
                    Timestamp = e.Timestamp,
                    EventType = "health",
                    HealthCategory = e.Category,
                    HealthStatus = e.Status,
                    SearchText = $"health: {e.Category} {e.Status} entries: " +
                                 string.Join(" ", e.Entries.Select(x => $"{x.Key}:{x.Value.Status}"))
                });

            return new HealthEventDocument
            {
                Id = docId,
                AppId = appId,
                ExpireAt = tags.Retention.ExpireAt(RetentionKind.Health, e.Timestamp),
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                Category = e.Category,
                Status = e.Status,
                Entries = e.Entries.ToDictionary(
                    x => x.Key,
                    x => new HealthEntryInfo
                    {
                        Status = x.Value.Status,
                        Description = x.Value.Description,
                        ExceptionMessage = x.Value.ExceptionMessage,
                        Data = x.Value.Data is not null
                            ? x.Value.Data.ToDictionary(d => d.Key, d => ConvertJsonValue(d.Value))
                            : null,
                        Duration = x.Value.Duration,
                        IntervalSeconds = x.Value.IntervalSeconds,
                        LastCheckedAt = x.Value.LastCheckedAt
                    })
            };
        }).ToList();

        search.Start(searchDocs); // indexed while the Mongo writes below run
        await InsertNewAsync(HealthEventsCollection, documents, d => d.Id, ct);

        // Surface distinct non-Healthy (category, status) pairs for the health-degraded alert condition.
        return events
            .Where(e => !string.Equals(e.Status, "Healthy", StringComparison.OrdinalIgnoreCase))
            .Select(e => new HealthSignal(e.Category, e.Status))
            .Distinct()
            .ToList();
    }

    /// <summary>The positions (in <paramref name="events" />) of the reports that change a category's status.</summary>
    private async Task<HashSet<int>> HealthChangesAsync(string appId, ResourceTags tags, List<HealthEventDto> events,
        CancellationToken ct)
    {
        var changed = new HashSet<int>();
        var collection = database.GetCollection<HealthEventDocument>(HealthEventsCollection);
        var f = Builders<HealthEventDocument>.Filter;
        foreach (var category in events.Select((e, i) => (e, i)).GroupBy(x => x.e.Category))
        {
            var ordered = category.OrderBy(x => x.e.Timestamp).ToList();
            var before = await collection
                .Find(f.Eq(d => d.AppId, appId) & f.Eq(d => d.Environment, tags.Environment)
                      & f.Eq(d => d.Host, tags.Host) & f.Eq(d => d.Category, category.Key)
                      & f.Lt(d => d.Timestamp, ordered[0].e.Timestamp))
                .SortByDescending(d => d.Timestamp)
                .Limit(1)
                .FirstOrDefaultAsync(ct);
            var last = before is null
                ? null
                : HealthSignature(before.Status, before.Entries.Select(x => (x.Key, x.Value.Status)));
            foreach (var (e, i) in ordered)
            {
                var signature = HealthSignature(e.Status, e.Entries.Select(x => (x.Key, x.Value.Status)));
                if (signature != last) changed.Add(i);
                last = signature;
            }
        }

        return changed;
    }

    internal static string HealthSignature(string status, IEnumerable<(string Check, string Status)> checks) =>
        status + "|" + string.Join(",", checks.OrderBy(c => c.Check, StringComparer.Ordinal)
            .Select(c => $"{c.Check}={c.Status}"));

    private async Task ProcessLogEvents(string appId, ResourceTags tags, string messageKey,
        List<LogEventDto> events, SearchWrites search, CancellationToken ct)
    {
        var searchDocs = new List<LogSearchDocument>();
        var documents = events.Select((e, i) =>
        {
            var docId = EventId(appId, messageKey, "log", i, e.Id);
            var level = LogLevels.Normalize(e.Level) ?? "Information";
            var properties = e.Properties?
                .Where(p => IsSafeFieldName(p.Key))
                .Take(64)
                .ToDictionary(p => p.Key, p => p.Value);

            var text = $"{e.Message} {string.Join(" ", properties?.Select(p => $"{p.Key}:{p.Value}") ?? [])} {e.Exception}";
            searchDocs.Add(new LogSearchDocument
            {
                Id = docId.ToString(),
                AppId = appId,
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                EventType = "log",
                TraceId = e.TraceId,
                Level = level,
                Category = Short(e.Category),
                ExceptionType = e.ExceptionType,
                SearchText = text.Length > MaxLogSearchText ? text[..MaxLogSearchText] : text
            });

            return new LogEventDocument
            {
                Id = docId,
                AppId = appId,
                ExpireAt = tags.Retention.ExpireAt(RetentionKind.Logs, e.Timestamp),
                Environment = tags.Environment,
                Release = tags.Release,
                Host = tags.Host,
                Timestamp = e.Timestamp,
                Level = level,
                Category = e.Category.Length > 512 ? e.Category[..512] : e.Category,
                Message = e.Message,
                MessageTemplate = e.MessageTemplate,
                EventId = e.EventId,
                EventName = e.EventName,
                Properties = properties is { Count: > 0 } ? properties : null,
                ExceptionType = e.ExceptionType,
                Exception = e.Exception,
                TraceId = e.TraceId,
                SpanId = e.SpanId
            };
        }).ToList();

        search.Start(searchDocs); // indexed while the Mongo writes below run
        await InsertNewAsync(LogEventsCollection, documents, d => d.Id, ct);
    }

    // OTLP spans. The _id comes from the app, trace and span ids, so an exporter's retry stores a span once.
    private async Task ProcessSpans(string appId, ResourceTags tags, List<SpanDto> spans, CancellationToken ct)
    {
        var documents = spans.Select(s => new SpanDocument
        {
            Id = SpanId(appId, s.TraceId, s.SpanId),
            AppId = appId,
            ExpireAt = tags.Retention.ExpireAt(RetentionKind.Http, s.StartTime),
            Environment = tags.Environment,
            Release = tags.Release,
            Host = tags.Host,
            TraceId = s.TraceId,
            SpanId = s.SpanId,
            ParentSpanId = s.ParentSpanId,
            Name = s.Name,
            Kind = s.Kind,
            Timestamp = s.StartTime,
            DurationMs = s.DurationMs,
            Status = s.Status,
            StatusMessage = s.StatusMessage,
            Service = s.Service,
            Scope = s.Scope,
            Attributes = s.Attributes?.ToDictionary(),
            Events = s.Events?.Select(e => new SpanEventDocument
            {
                Timestamp = e.Timestamp, Name = e.Name, Attributes = e.Attributes?.ToDictionary()
            }).ToList()
        }).ToList();

        await InsertNewAsync(SpansCollection, documents, d => d.Id, ct);
    }

    internal static ObjectId SpanId(string appId, string traceId, string spanId) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{appId}:span:{traceId}:{spanId}")).AsSpan(0, 12).ToArray());

    // Property names become Mongo field names: no empty names, '$' prefixes or dots.
    private static bool IsSafeFieldName(string name) =>
        name.Length is > 0 and <= 128 && name[0] != '$' && !name.Contains('.') && !name.Contains('\0');

    // The SDK reports events it had to drop (queue full) with its next batch; shown on the app's overview.
    private async Task RecordDroppedEvents(BatchLogReceived batch, string messageKey, RetentionPolicy retention,
        CancellationToken ct)
    {
        logger.LogWarning("App {AppId} reports {Dropped} dropped event(s) (SDK queue was full)", batch.AppId,
            batch.DroppedEvents);

        await InsertNewAsync(SdkDropsCollection, [
            new SdkDropDocument
            {
                Id = EventId(batch.AppId, messageKey, "dropped", 0, batch.BatchId),
                AppId = batch.AppId,
                ExpireAt = retention.ExpireAt(RetentionKind.Metrics, batch.FlushedAt),
                Environment = batch.Environment,
                Release = batch.Release,
                Host = batch.Host,
                Timestamp = batch.FlushedAt,
                Dropped = batch.DroppedEvents!.Value
            }
        ], d => d.Id, ct);
    }

    // Inserts the documents whose _id is not stored yet and leaves existing ones untouched ("insert if
    // absent"), so a redelivered or resent batch stores nothing twice. Unordered, so a duplicate does not
    // stop the rest; duplicate-key errors are the expected outcome for already stored events.
    private async Task InsertNewAsync<T>(string collectionName, IReadOnlyList<T> documents,
        Func<T, ObjectId> idSelector, CancellationToken ct)
    {
        if (documents.Count == 0) return;

        var started = Stopwatch.GetTimestamp();
        try
        {
            await database.GetCollection<T>(collectionName)
                .InsertManyAsync(documents, new InsertManyOptions { IsOrdered = false }, ct);
            stats.MongoWrite(collectionName, started);
        }
        catch (MongoBulkWriteException<T> ex) when (ex.WriteErrors.All(e => e.Category == ServerErrorCategory.DuplicateKey)
                                                   && ex.WriteConcernError is null)
        {
            stats.MongoWrite(collectionName, started);
            logger.LogDebug("{Count} {Collection} document(s) were already stored", ex.WriteErrors.Count,
                collectionName);
        }
    }

    // Cuts a string so its UTF-8 encoding is at most maxBytes, without splitting a multi-byte character.
    private static string? TruncateToUtf8Bytes(string? value, int maxBytes)
    {
        if (string.IsNullOrEmpty(value) || Encoding.UTF8.GetByteCount(value) <= maxBytes) return value;

        var bytes = Encoding.UTF8.GetBytes(value);
        var count = maxBytes;
        while (count > 0 && (bytes[count] & 0b1100_0000) == 0b1000_0000)
            count--;

        return Encoding.UTF8.GetString(bytes, 0, count);
    }

    // 12-byte ObjectId derived from a stable per-event key: the SDK's event GUID (scoped to the app, so one
    // app cannot overwrite another's events by reusing a GUID), else the message id and the event's
    // position. The primary read sort is Timestamp with _id only as a tiebreaker, so a non-time-encoded _id
    // is fine here.
    internal static ObjectId EventId(string appId, string messageKey, string kind, int index, Guid? eventId)
    {
        var key = eventId is { } id && id != Guid.Empty
            ? $"{appId}:{kind}:{id:N}"
            : $"{messageKey}:{kind}:{index}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new ObjectId(hash.AsSpan(0, 12).ToArray());
    }

    private const int IndexAttempts = 3;

    // Data streams accept only "create": a redelivered batch hits 409 for documents already written,
    // which means "already there", not a failure. Every item of the bulk response is checked:
    //  - 429 or 5xx (or the whole request failing): only those documents are sent again, up to
    //    IndexAttempts times with backoff; still failing, the batch fails and RabbitMQ redelivers it
    //    (and dead-letters it after the delivery limit). The Mongo writes are idempotent, so that is safe.
    //  - any other error (a mapping or validation error): retrying cannot help, so the document is logged,
    //    counted (WorkerStats) and skipped; the event itself is already stored in Mongo.
    private async Task IndexSearchDocuments(List<LogSearchDocument> docs, CancellationToken ct)
    {
        var pending = docs;
        for (var attempt = 1;; attempt++)
        {
            var started = Stopwatch.GetTimestamp();
            var response = await elasticClient.BulkAsync(b => b
                .Index(ElasticIndexInitializer.DataStream)
                .CreateMany(pending, (op, d) => op.Id(d.Id)), ct);
            stats.SearchWrite(started);

            List<LogSearchDocument> retry;
            string reason;
            if (response.Items.Count == 0 && !response.IsValidResponse)
            {
                // The request as a whole failed (unreachable, overloaded, 5xx): everything is retried.
                retry = pending;
                reason = response.ApiCallDetails?.HttpStatusCode is { } code
                    ? $"HTTP {code}"
                    : response.ApiCallDetails?.OriginalException?.Message ?? "no response";
            }
            else
            {
                var failed = response.ItemsWithErrors.Where(i => i.Status != 409).ToList();
                var retryIds = failed.Where(i => IsTransient(i.Status)).Select(i => i.Id).ToHashSet();
                var rejected = failed.Where(i => !IsTransient(i.Status)).ToList();
                if (rejected.Count > 0)
                {
                    stats.SearchRejected(rejected.Count);
                    logger.LogError("Elasticsearch rejected {Count} search document(s); they are skipped: {Errors}",
                        rejected.Count,
                        JsonSerializer.Serialize(rejected.Take(5).Select(i => new { i.Id, i.Status, i.Error?.Type, i.Error?.Reason })));
                }

                retry = pending.Where(d => retryIds.Contains(d.Id)).ToList();
                reason = retry.Count > 0
                    ? $"HTTP {failed.First(i => IsTransient(i.Status)).Status}"
                    : "";
            }

            if (retry.Count == 0) return;
            if (attempt == IndexAttempts)
                throw new InvalidOperationException(
                    $"Elasticsearch did not take {retry.Count} search document(s) after {IndexAttempts} attempts ({reason}).");

            var delay = TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt - 1) + Random.Shared.Next(0, 250));
            logger.LogWarning("Elasticsearch did not take {Count} search document(s) ({Reason}); retrying in {Delay} ms",
                retry.Count, reason, (int)delay.TotalMilliseconds);
            await Task.Delay(delay, ct);
            pending = retry;
        }
    }

    private static bool IsTransient(int status) => status is 429 or >= 500;

    // Only the documented body statuses are stored; anything else from a foreign client is dropped.
    private static string? KnownStatus(string? status) =>
        status is not null && BodyStatus.All.Contains(status) ? status : null;

    private static string? Short(string? value) => value is { Length: > 200 } ? value[..200] : value;

    // System.Text.Json materializes `object?` values as JsonElement, which the MongoDB driver
    // cannot serialize. Normalize to CLR primitives / List / Dictionary so inserts succeed.
    private static object? ConvertJsonValue(object? value)
    {
        return value is JsonElement element ? ConvertJsonElement(element) : value;
    }

    private static object? ConvertJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True or JsonValueKind.False => element.GetBoolean(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.Array => element.EnumerateArray().Select(ConvertJsonElement).ToList(),
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(p => p.Name, p => ConvertJsonElement(p.Value)),
            _ => element.GetRawText()
        };
    }

    private static InnerExceptionInfo? MapInnerException(InnerExceptionInfoDto? dto)
    {
        if (dto is null) return null;
        return new InnerExceptionInfo
        {
            Type = dto.Type,
            Message = dto.Message,
            StackTrace = dto.StackTrace,
            InnerException = MapInnerException(dto.InnerException)
        };
    }

    // Process-wide resource tags lifted off the batch and stamped onto every event document.
    // Also carries the app's retention, which every stored document's ExpireAt comes from, and whether its
    // bodies may be written to the search index.
    /// <summary>The batch's search indexing requests, started as each kind's documents are ready.</summary>
    private sealed class SearchWrites(Func<List<LogSearchDocument>, Task> index)
    {
        private readonly List<Task> _writes = [];

        public void Start(List<LogSearchDocument> docs)
        {
            if (docs.Count == 0) return;
            var write = index(docs);
            lock (_writes) _writes.Add(write);
        }

        public Task CompleteAsync()
        {
            lock (_writes) return Task.WhenAll(_writes);
        }
    }

    private readonly record struct ResourceTags(string? Environment, string? Release, string? Host,
        RetentionPolicy Retention, bool IncludeBodiesInSearch);
}