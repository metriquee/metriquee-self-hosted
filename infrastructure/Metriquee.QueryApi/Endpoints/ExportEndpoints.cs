using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Auth;
using Metriquee.QueryApi.Common;
using Metriquee.QueryApi.Configuration;
using Metriquee.QueryApi.Reads;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Metriquee.QueryApi.Endpoints.EndpointHelpers;

namespace Metriquee.QueryApi.Endpoints;

/// <summary>
///     CSV or JSON downloads of the request, exception and log lists, with the same filters as the lists, streamed
///     page by page up to <see cref="MaxRows" /> rows. Every role may export what it can read.
/// </summary>
public static class ExportEndpoints
{
    public const int MaxRows = 100_000;
    private const int PageSize = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WebApplication MapExportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/apps/{appId}").AddEndpointFilter<OperatorAuthFilter>();

        api.MapGet("/http/export", (
            string appId, string? format, string? from, string? to, string? path, string? route, string? method,
            string? status, double? minDuration, string? env, string? release, string? user, string? tag,
            AppRegistry registry, HttpReads http, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryFormat(format, out var fmt, out var formatError)) return formatError;
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;
            if (!QueryEndpoints.TryHttpFilters(status, tag, out var statusFilter, out var tagFilter, out var filterError))
                return filterError;

            return Stream(fmt, $"requests-{resolved.AppId}", async cursor =>
                await http.ListAsync(resolved.AppId, range, path, route, method, statusFilter, minDuration,
                    Cursor.TryDecode(cursor, out var c) ? c : null, PageSize, ct, env, release, user, tagFilter), ct);
        });

        api.MapGet("/exceptions/export", (
            string appId, string? format, string? from, string? to, string? type, string? path, string? env,
            string? release, string? status, string? assignee,
            AppRegistry registry, ExceptionReads exceptions, IOptions<QueryLimitsSettings> limits,
            CancellationToken ct) =>
        {
            if (!TryFormat(format, out var fmt, out var formatError)) return formatError;
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;

            return Stream(fmt, $"exceptions-{resolved.AppId}", async cursor =>
                await exceptions.GroupsAsync(resolved.AppId, range, type, path, OffsetCursor.Decode(cursor), PageSize,
                    ct, env, release, status, assignee), ct);
        });

        api.MapGet("/logs/export", (
            string appId, string? format, string? from, string? to, string? level, string? minLevel,
            string? category, string? q, string? traceId, [FromQuery] string[]? prop, string? env, string? release,
            AppRegistry registry, LogReads logs, IOptions<QueryLimitsSettings> limits, CancellationToken ct) =>
        {
            if (!TryFormat(format, out var fmt, out var formatError)) return formatError;
            if (!TryApp(registry, appId, out var resolved, out var appError)) return appError;
            if (!TryRange(from, to, limits.Value, out var range, out var rangeError)) return rangeError;
            if (!QueryEndpoints.TryLogFilters(level, minLevel, prop, out var levels, out var properties,
                    out var filterError))
                return filterError;

            var filters = new LogReads.Filters(levels, category, q, traceId, properties, env, release);
            return Stream(fmt, $"logs-{resolved.AppId}", async cursor =>
                await logs.ListAsync(resolved.AppId, range, filters, Cursor.TryDecode(cursor, out var c) ? c : null,
                    PageSize, ct), ct);
        });

        return app;
    }

    private static bool TryFormat(string? format, out string fmt, out IResult error)
    {
        fmt = (format ?? "csv").ToLowerInvariant();
        error = Results.Empty;
        if (fmt is "csv" or "json") return true;
        error = ApiResults.BadRequest("Parameter 'format' must be csv or json.");
        return false;
    }

    private static IResult Stream<T>(string format, string name, Func<string?, Task<Paged<T>>> page,
        CancellationToken ct)
    {
        var file = $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmm}.{format}";
        return format == "csv"
            ? Results.Stream(body => WriteCsvAsync(body, page, ct), "text/csv; charset=utf-8", file)
            : Results.Stream(body => WriteJsonAsync(body, page, ct), "application/json; charset=utf-8", file);
    }

    private static async IAsyncEnumerable<T> RowsAsync<T>(Func<string?, Task<Paged<T>>> page)
    {
        string? cursor = null;
        var rows = 0;
        do
        {
            var current = await page(cursor);
            foreach (var item in current.Items)
            {
                if (rows++ >= MaxRows) yield break;
                yield return item;
            }

            cursor = current.NextCursor;
        } while (cursor is not null);
    }

    private static async Task WriteJsonAsync<T>(Stream body, Func<string?, Task<Paged<T>>> page, CancellationToken ct)
    {
        // The serializer flushes its writer synchronously, which the response stream refuses, so rows are
        // written to a buffer and the buffer is copied to the response asynchronously.
        var buffer = new ArrayBufferWriter<byte>(64 * 1024);
        await using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartArray();
        await foreach (var row in RowsAsync(page))
        {
            JsonSerializer.Serialize(writer, row, Json);
            if (buffer.WrittenCount > 64 * 1024) await CopyAsync();
        }

        writer.WriteEndArray();
        await CopyAsync();
        return;

        async Task CopyAsync()
        {
            writer.Flush();
            await body.WriteAsync(buffer.WrittenMemory, ct);
            buffer.ResetWrittenCount();
        }
    }

    private static async Task WriteCsvAsync<T>(Stream body, Func<string?, Task<Paged<T>>> page, CancellationToken ct)
    {
        var columns = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        // The byte-order mark makes Excel read the file as UTF-8.
        await using var writer = new StreamWriter(body, new UTF8Encoding(true), 64 * 1024) { NewLine = "\r\n" };
        await writer.WriteLineAsync(string.Join(',', columns.Select(c => Csv(JsonNamingPolicy.CamelCase.ConvertName(c.Name)))));
        await foreach (var row in RowsAsync(page))
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(string.Join(',', columns.Select(c => Csv(Cell(c.GetValue(row))))));
        }
    }

    /// <summary>One value as text: dates in ISO 8601, nested values as JSON.</summary>
    public static string Cell(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        DateTime d => d.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        IFormattable f when value.GetType().IsPrimitive || value is decimal => f.ToString(null, CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        Enum e => e.ToString(),
        IEnumerable or not null => JsonSerializer.Serialize(value, Json)
    };

    /// <summary>
    ///     Quotes a CSV field when needed, and defuses text a spreadsheet would run as a formula
    ///     (a leading =, +, -, @, tab or carriage return gets a ' in front).
    /// </summary>
    public static string Csv(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
                             && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
