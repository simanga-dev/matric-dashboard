using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Generates past paper thumbnails in object storage at <see cref="Parsing.PastPaperThumbnailRules.KeyFor"/>.
/// </summary>
public interface IPastPaperThumbnailService
{
    /// <summary>
    /// Generates the thumbnail for the paper stored at <paramref name="paperKey"/>. Non-PDF papers are skipped.
    /// Unless <paramref name="force"/> is <c>true</c>, an existing thumbnail is kept and a paper with a failure
    /// marker is not retried. A permanent render failure writes a failure marker; a success removes it.
    /// </summary>
    /// <param name="paperKey">
    /// The object key of the paper (e.g. <c>exam_papers/.../Paper.pdf</c>); must satisfy
    /// <see cref="Parsing.PastPaperThumbnailRules.IsValidPaperKey"/>.
    /// </param>
    /// <param name="force"><c>true</c> to overwrite an existing thumbnail and ignore a failure marker.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The outcome on success. A <c>Validation</c> failure means the key is invalid or the PDF cannot be
    /// rendered (permanent), <c>NotFound</c> means the paper no longer exists (permanent), and
    /// <c>ServiceUnavailable</c> means storage or the renderer was unavailable (transient, safe to retry).
    /// </returns>
    Task<Result<PastPaperThumbnailOutcome>> GenerateAsync(
        string paperKey, bool force, CancellationToken cancellationToken);

    /// <summary>
    /// Lists every past paper PDF and generates the thumbnails that are missing, one document at a time.
    /// Papers with a failure marker, invalid keys, and objects above the upload size limit are skipped without
    /// being downloaded. An unexpected error on one paper is counted as a failure and the run continues.
    /// Stops early (returning the counts so far) when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The generated, skipped, and failed counts, or a <c>ServiceUnavailable</c> failure when storage
    /// could not be listed.
    /// </returns>
    Task<Result<PastPaperThumbnailBackfillOutput>> BackfillMissingAsync(CancellationToken cancellationToken);
}
