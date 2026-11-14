using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.RecurringJobs;

/// <summary>
/// Generates thumbnails for past paper PDFs that do not have one yet: papers uploaded before server-side
/// generation existed, uploads whose one-off job failed, or bulk imports that skipped thumbnails.
/// Runs daily at 03:30 UTC (off-peak) and processes documents sequentially. Stops early on host shutdown;
/// the next run resumes because only missing thumbnails are considered. Never retried by Hangfire: a failed
/// run would re-list storage repeatedly, and tomorrow's run picks up the same work.
/// </summary>
[AutomaticRetry(Attempts = 0)]
internal sealed class PastPaperThumbnailBackfillJob(
    IPastPaperThumbnailService thumbnailService,
    IHostApplicationLifetime applicationLifetime,
    ILogger<PastPaperThumbnailBackfillJob> logger) : IRecurringJobDefinition
{
    /// <inheritdoc />
    public string JobId => "past-paper-thumbnail-backfill";

    /// <inheritdoc />
    public string CronExpression => "30 3 * * *";

    /// <inheritdoc />
    public async Task ExecuteAsync()
    {
        var result = await thumbnailService.BackfillMissingAsync(applicationLifetime.ApplicationStopping);
        if (!result.IsSuccess)
        {
            // Logged by the service. Not rethrown: the run is simply skipped until tomorrow.
            logger.LogWarning("Past paper thumbnail backfill did not run: {Error}", result.Error);
            return;
        }

        var counts = result.Value;
        logger.LogInformation(
            "Past paper thumbnail backfill {State}: {Generated} generated, {Skipped} skipped, {Failed} failed",
            counts.Cancelled ? "cancelled" : "completed", counts.Generated, counts.Skipped, counts.Failed);
    }
}
