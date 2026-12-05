namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Schedules text indexing for a past paper to run in the background.
/// </summary>
public interface IPastPaperIndexQueue
{
    /// <summary>
    /// Queues text indexing for the paper stored at <paramref name="paperKey"/>. Returns as soon as the work is
    /// queued. Throws when the queue's backing store is unavailable, so callers that must not fail should catch
    /// and log.
    /// </summary>
    /// <param name="paperKey">The object key of the paper.</param>
    void Enqueue(string paperKey);
}
