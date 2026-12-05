namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Schedules thumbnail generation for a past paper to run in the background.
/// </summary>
public interface IPastPaperThumbnailQueue
{
    /// <summary>
    /// Queues thumbnail generation for the paper stored at <paramref name="paperKey"/>. Returns as soon as the
    /// work is queued; it does not wait for the thumbnail. Throws when the queue's backing store is unavailable,
    /// so callers that must not fail should catch and log.
    /// </summary>
    /// <param name="paperKey">The object key of the uploaded paper.</param>
    void Enqueue(string paperKey);
}
