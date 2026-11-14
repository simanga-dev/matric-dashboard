using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Renders the first page of a PDF document to a bounded WebP thumbnail image.
/// </summary>
public interface IPdfThumbnailRenderer
{
    /// <summary>
    /// Renders page one of <paramref name="pdf"/> so that its longest side is at most
    /// <see cref="Parsing.PastPaperThumbnailRules.MaxDimension"/> pixels (aspect ratio kept, transparent areas
    /// painted white) and encodes it as WebP. The stream is read from its current position and is not disposed;
    /// it does not need to be seekable. Documents larger than
    /// <see cref="Parsing.PastPaperUploadRules.MaxFileSizeBytes"/> are rejected.
    /// </summary>
    /// <param name="pdf">The PDF content.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The encoded WebP bytes; a <c>Validation</c> failure when the document is too large, corrupt, encrypted,
    /// or has no pages, or when rendering crashes or times out (permanent: the same document fails the same
    /// way again); or a <c>ServiceUnavailable</c> failure when the renderer is missing, fails to start, or
    /// fails in an unrecognised way, when temp storage is unavailable, or when the content could not be read
    /// (transient).
    /// </returns>
    Task<Result<byte[]>> RenderFirstPageAsync(Stream pdf, CancellationToken cancellationToken);
}
