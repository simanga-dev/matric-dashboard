using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Keeps the past paper full-text index in step with object storage.
/// </summary>
public interface IPastPaperIndexService
{
    /// <summary>
    /// Extracts and indexes the text of the paper stored at <paramref name="paperKey"/>, replacing any earlier
    /// chunks. Non-PDF papers are skipped. Unless <paramref name="force"/> is <c>true</c>, a paper whose index
    /// already describes the stored object (same key and last-modified time) is left alone, including one whose
    /// earlier extraction failed permanently. A permanent failure is recorded so it is not retried until the
    /// object changes.
    /// </summary>
    /// <param name="paperKey">
    /// The object key of the paper; must satisfy <see cref="Parsing.PastPaperThumbnailRules.IsValidPaperKey"/>.
    /// </param>
    /// <param name="force"><c>true</c> to re-index even when the index is current.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The outcome on success. <c>Validation</c> means the key is invalid or the text cannot be extracted
    /// (permanent), <c>NotFound</c> means the paper no longer exists (permanent), and <c>ServiceUnavailable</c>
    /// means storage, the extractor, or the database was unavailable (transient, safe to retry).
    /// </returns>
    Task<Result<PastPaperIndexOutcome>> IndexAsync(string paperKey, bool force, CancellationToken cancellationToken);

    /// <summary>
    /// Lists every catalog PDF, removes index entries for papers no longer in storage, and indexes up to
    /// <paramref name="batchSize"/> PDFs that are missing from the index or whose stored object changed, one at
    /// a time. An unexpected error on one paper is counted as a failure and the run continues. Stops early
    /// (returning the counts so far) when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <param name="batchSize">The most PDFs to index in this run.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The run's counts, or a <c>ServiceUnavailable</c> failure when storage could not be listed.</returns>
    Task<Result<PastPaperIndexBackfillOutput>> BackfillAsync(int batchSize, CancellationToken cancellationToken);
}
