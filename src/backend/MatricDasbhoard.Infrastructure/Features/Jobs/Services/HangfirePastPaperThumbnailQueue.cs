using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.Services;

/// <summary>
/// Queues <see cref="PastPaperThumbnailJob"/> as a Hangfire fire-and-forget job.
/// </summary>
internal sealed class HangfirePastPaperThumbnailQueue(
    IBackgroundJobClient backgroundJobClient,
    ILogger<HangfirePastPaperThumbnailQueue> logger) : IPastPaperThumbnailQueue
{
    /// <inheritdoc />
    public void Enqueue(string paperKey)
    {
        // Hangfire substitutes its own shutdown token for the CancellationToken argument at execution time.
        var jobId = backgroundJobClient.Enqueue<PastPaperThumbnailJob>(
            job => job.ExecuteAsync(paperKey, CancellationToken.None));
        logger.LogInformation("Queued thumbnail job '{JobId}' for '{Key}'", jobId, paperKey);
    }
}
