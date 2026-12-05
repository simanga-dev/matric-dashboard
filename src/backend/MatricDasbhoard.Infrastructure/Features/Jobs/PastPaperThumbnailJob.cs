using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs;

/// <summary>
/// One-off background job that generates the thumbnail for a newly uploaded past paper.
/// <para>
/// Transient storage failures throw so Hangfire retries a small, bounded number of times. Permanent failures
/// (a corrupt, encrypted, or empty PDF, or a paper deleted before the job ran) complete without throwing,
/// so they are never retried: the thumbnail endpoint keeps returning 404 and clients fall back.
/// </para>
/// </summary>
internal sealed class PastPaperThumbnailJob(
    IPastPaperThumbnailService thumbnailService,
    ILogger<PastPaperThumbnailJob> logger)
{
    /// <summary>
    /// The dedicated Hangfire queue, served by a single worker (see <c>AddJobScheduling</c>).
    /// </summary>
    internal const string QueueName = "thumbnails";

    /// <summary>
    /// The number of Hangfire retries after the first attempt for a transient failure.
    /// </summary>
    internal const int RetryAttempts = 3;

    /// <summary>
    /// Generates the thumbnail for <paramref name="paperKey"/>, keeping an existing one.
    /// </summary>
    /// <param name="paperKey">The object key of the uploaded paper. Serialized by Hangfire.</param>
    /// <param name="cancellationToken">Supplied by Hangfire; cancelled on server shutdown.</param>
    /// <exception cref="InvalidOperationException">Thrown on transient storage failure to trigger a retry.</exception>
    [Queue(QueueName)]
    [AutomaticRetry(Attempts = RetryAttempts, OnAttemptsExceeded = AttemptsExceededAction.Fail)]
    public async Task ExecuteAsync(string paperKey, CancellationToken cancellationToken)
    {
        var result = await thumbnailService.GenerateAsync(paperKey, force: false, cancellationToken);
        if (result.IsSuccess)
        {
            logger.LogInformation("Thumbnail job for '{Key}' finished: {Outcome}", paperKey, result.Value);
            return;
        }

        if (result.ErrorType == ErrorType.ServiceUnavailable)
        {
            // Hangfire's retry filter only reacts to exceptions; the failure is already logged by the service.
            throw new InvalidOperationException(result.Error);
        }

        logger.LogWarning("Thumbnail job for '{Key}' failed permanently ({ErrorType}); not retrying",
            paperKey, result.ErrorType);
    }
}
