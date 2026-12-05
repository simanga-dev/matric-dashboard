using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.Services;

/// <summary>
/// Queues <see cref="PastPaperIndexJob"/> as a Hangfire fire-and-forget job.
/// </summary>
internal sealed class HangfirePastPaperIndexQueue(
    IBackgroundJobClient backgroundJobClient,
    ILogger<HangfirePastPaperIndexQueue> logger) : IPastPaperIndexQueue
{
    /// <inheritdoc />
    public void Enqueue(string paperKey)
    {
        // Hangfire substitutes its own shutdown token for the CancellationToken argument at execution time.
        var jobId = backgroundJobClient.Enqueue<PastPaperIndexJob>(
            job => job.ExecuteAsync(paperKey, CancellationToken.None));
        logger.LogInformation("Queued text index job '{JobId}' for '{Key}'", jobId, paperKey);
    }
}
