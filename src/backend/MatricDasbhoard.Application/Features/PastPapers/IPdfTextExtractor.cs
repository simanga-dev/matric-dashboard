using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Extracts the text layer of a PDF document, page by page.
/// </summary>
public interface IPdfTextExtractor
{
    /// <summary>
    /// Extracts the raw text of every page of <paramref name="pdf"/> in content order. The stream is read from
    /// its current position and is not disposed; it does not need to be seekable. Documents larger than
    /// <see cref="Parsing.PastPaperUploadRules.MaxFileSizeBytes"/> are rejected. Text is returned as extracted;
    /// callers normalise it.
    /// </summary>
    /// <param name="pdf">The PDF content.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// One entry per page (pages without text have empty text); a <c>Validation</c> failure when the document is
    /// too large, corrupt, encrypted, or has no pages, or when extraction crashes or times out (permanent); or a
    /// <c>ServiceUnavailable</c> failure when the extractor is missing, fails to start, or fails in an
    /// unrecognised way, when temp storage is unavailable, or when the content could not be read (transient).
    /// </returns>
    Task<Result<IReadOnlyList<PdfPageText>>> ExtractPagesAsync(Stream pdf, CancellationToken cancellationToken);
}
