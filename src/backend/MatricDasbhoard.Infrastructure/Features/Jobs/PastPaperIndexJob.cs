using Hangfire;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs;

/// <summary>
/// One-off background job that indexes the text of a newly uploaded past paper.
/// <para>
/// Runs on the single-worker <see cref="PastPaperThumbnailJob.QueueName"/> queue, which serialises all PDF
/// child-process work (thumbnails and text extraction). Transient failures throw so Hangfire retries a small,
/// bounded number of times; permanent failures complete without throwing and are recorded by the service so
/// the backfill does not retry them.
/// </para>
/// </summary>
internal sealed class PastPaperIndexJob(
    IPastPaperIndexService indexService,
    ILogger<PastPaperIndexJob> logger)
{
    /// <summary>
    /// The number of Hangfire retries after the first attempt for a transient failure.
    /// </summary>
    internal const int RetryAttempts = 3;

    /// <summary>
    /// Indexes the text of <paramref name="paperKey"/>, keeping a current index.
    /// </summary>
    /// <param name="paperKey">The object key of the uploaded paper. Serialized by Hangfire.</param>
    /// <param name="cancellationToken">Supplied by Hangfire; cancelled on server shutdown.</param>
    /// <exception cref="InvalidOperationException">Thrown on transient failure to trigger a retry.</exception>
    [Queue(PastPaperThumbnailJob.QueueName)]
    [AutomaticRetry(Attempts = RetryAttempts, OnAttemptsExceeded = AttemptsExceededAction.Fail)]
    public async Task ExecuteAsync(string paperKey, CancellationToken cancellationToken)
    {
        var result = await indexService.IndexAsync(paperKey, force: false, cancellationToken);
        if (result.IsSuccess)
        {
            logger.LogInformation("Text index job for '{Key}' finished: {Outcome}", paperKey, result.Value);
            return;
        }

        if (result.ErrorType == ErrorType.ServiceUnavailable)
        {
            // Hangfire's retry filter only reacts to exceptions; the failure is already logged by the service.
            throw new InvalidOperationException(result.Error);
        }

        logger.LogWarning("Text index job for '{Key}' failed permanently ({ErrorType}); not retrying",
            paperKey, result.ErrorType);
    }
}
