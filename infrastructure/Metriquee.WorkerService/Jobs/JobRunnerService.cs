using Metriquee.Shared.Jobs;

namespace Metriquee.WorkerService.Jobs;

/// <summary>One kind of background job.</summary>
public interface IJobHandler
{
    string Type { get; }

    /// <summary>Runs the job from the start. A job may run again after a failure, so it must be safe to repeat.</summary>
    Task RunAsync(JobDocument job, JobProgress progress, CancellationToken ct);
}

/// <summary>Reports a running job's progress (and so renews its lease).</summary>
public sealed class JobProgress(JobStore store, string jobId)
{
    public Task StepAsync(int done, int total, string? step, CancellationToken ct) =>
        store.ProgressAsync(jobId, done, total, step, ct);
}

/// <summary>
///     Runs the jobs the query API queues (retention changes, app deletion), one at a time per worker. Every
///     worker replica polls the shared queue; a claim is atomic, so a job runs on one worker, and a lease that
///     is renewed while it runs hands it to another worker if this one stops.
/// </summary>
public sealed class JobRunnerService(
    JobStore jobs,
    IEnumerable<IJobHandler> handlers,
    ILogger<JobRunnerService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private readonly Dictionary<string, IJobHandler> _handlers = handlers.ToDictionary(h => h.Type);

    /// <summary>When the queue was last checked, for the readiness view of background work.</summary>
    public DateTime? LastPollAt { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await jobs.EnsureIndexesAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not ensure the jobs indexes; jobs still run");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            JobDocument? job = null;
            try
            {
                LastPollAt = DateTime.UtcNow;
                job = await jobs.ClaimNextAsync(stoppingToken);
                if (job is null)
                {
                    await Task.Delay(PollInterval, stoppingToken);
                    continue;
                }

                await RunAsync(job, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Job queue poll failed; retrying");
                await Task.Delay(PollInterval * 5, stoppingToken);
            }
        }
    }

    private async Task RunAsync(JobDocument job, CancellationToken stoppingToken)
    {
        if (!_handlers.TryGetValue(job.Type, out var handler))
        {
            logger.LogError("Job {JobId} has unknown type {Type}", job.Id, job.Type);
            job.Attempts = JobStore.MaxAttempts;
            await jobs.FailAsync(job, $"Unknown job type '{job.Type}'.", stoppingToken);
            return;
        }

        logger.LogInformation("Running job {JobId} ({Type}) for app {AppId}, attempt {Attempt}", job.Id, job.Type,
            job.AppId, job.Attempts);

        // Keeps the lease while a single long step (a large delete) runs.
        using var renewal = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewing = RenewWhileRunningAsync(job.Id, renewal.Token);
        try
        {
            await handler.RunAsync(job, new JobProgress(jobs, job.Id), stoppingToken);
            await jobs.CompleteAsync(job.Id, stoppingToken);
            logger.LogInformation("Job {JobId} ({Type}) finished", job.Id, job.Type);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The lease runs out and another worker (or this one after a restart) takes the job over.
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {JobId} ({Type}) failed on attempt {Attempt}", job.Id, job.Type, job.Attempts);
            await jobs.FailAsync(job, ex.Message, stoppingToken);
        }
        finally
        {
            await renewal.CancelAsync();
            try
            {
                await renewing;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task RenewWhileRunningAsync(string jobId, CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(JobStore.Lease / 4, ct);
            try
            {
                await jobs.RenewAsync(jobId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not renew the lease of job {JobId}", jobId);
            }
        }
    }
}
