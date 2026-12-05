using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Write operations on the past paper catalog, for callers holding the past paper management permission.
/// </summary>
public interface IPastPaperAdminService
{
    /// <summary>
    /// Validates and stores a PDF past paper under the catalog layout, then invalidates the cached
    /// catalog so the paper is listed on the next request. Thumbnails are not generated server-side;
    /// the thumbnail endpoint returns 404 for the new paper until one is produced out of band.
    /// </summary>
    /// <param name="input">The file and its catalog metadata.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The new paper (with no memo link yet), a <c>Validation</c> failure for an invalid file or
    /// metadata, a <c>Conflict</c> failure when a paper with the same storage key (compared
    /// case-insensitively) already exists, or a <c>ServiceUnavailable</c> failure when storage cannot be
    /// listed or rejects the upload. Existing objects are never overwritten.
    /// </returns>
    Task<Result<PastPaperOutput>> UploadAsync(UploadPastPaperInput input, CancellationToken cancellationToken);
}
