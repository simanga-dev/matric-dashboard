using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.Services;

/// <summary>
/// Used when <c>JobScheduling:Enabled</c> is <c>false</c>: nothing is queued, and the thumbnail endpoint keeps
/// returning 404 for the paper until thumbnails are generated another way.
/// </summary>
internal sealed class DisabledPastPaperThumbnailQueue(
    ILogger<DisabledPastPaperThumbnailQueue> logger) : IPastPaperThumbnailQueue
{
    /// <inheritdoc />
    public void Enqueue(string paperKey) =>
        logger.LogInformation("Job scheduling is disabled; no thumbnail queued for '{Key}'", paperKey);
}
