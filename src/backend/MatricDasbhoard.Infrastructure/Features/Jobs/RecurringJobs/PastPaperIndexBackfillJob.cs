using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.RecurringJobs;

/// <summary>
/// Keeps the past paper text index in step with object storage: removes entries for papers that left the
/// catalog and indexes up to <see cref="BatchSize"/> PDFs that are missing or whose stored object changed.
/// Runs hourly at minute 15 so a fresh deployment indexes the whole catalog within hours while each run stays
/// short; it can also be triggered from the admin jobs page. Never retried by Hangfire: the next run picks up
/// the same work.
/// </summary>
[AutomaticRetry(Attempts = 0)]
internal sealed class PastPaperIndexBackfillJob(
    IPastPaperIndexService indexService,
    IHostApplicationLifetime applicationLifetime,
    ILogger<PastPaperIndexBackfillJob> logger) : IRecurringJobDefinition
{
    /// <summary>The most PDFs indexed per run.</summary>
    internal const int BatchSize = 30;

    /// <inheritdoc />
    public string JobId => "past-paper-index-backfill";

    /// <inheritdoc />
    public string CronExpression => "15 * * * *";

    /// <inheritdoc />
    public async Task ExecuteAsync()
    {
        var result = await indexService.BackfillAsync(BatchSize, applicationLifetime.ApplicationStopping);
        if (!result.IsSuccess)
        {
            // Logged by the service. Not rethrown: the run is simply skipped until the next one.
            logger.LogWarning("Past paper text index backfill did not run: {Error}", result.Error);
            return;
        }

        var counts = result.Value;
        logger.LogInformation(
            "Past paper text index backfill {State}: {Indexed} indexed, {Skipped} skipped, {Failed} failed, {Removed} removed, {Remaining} remaining",
            counts.Cancelled ? "cancelled" : "completed", counts.Indexed, counts.Skipped, counts.Failed,
            counts.Removed, counts.Remaining);
    }
}
