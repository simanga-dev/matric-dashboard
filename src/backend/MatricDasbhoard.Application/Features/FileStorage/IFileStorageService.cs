using MatricDasbhoard.Application.Features.FileStorage.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.FileStorage;

/// <summary>
/// Provides generic file storage operations against an S3-compatible object store.
/// </summary>
public interface IFileStorageService
{
    /// <summary>
    /// Uploads a file to the object store.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="data">The file contents.</param>
    /// <param name="contentType">The MIME content type of the file.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A Result indicating success or failure.</returns>
    Task<Result> UploadAsync(string key, byte[] data, string contentType, CancellationToken ct);

    /// <summary>
    /// Streams a new object into the store only when no object exists at <paramref name="key"/>
    /// (conditional create via <c>If-None-Match: *</c>), so a concurrent writer can never be overwritten.
    /// The stream is read from its current position and is not disposed.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="content">The file content.</param>
    /// <param name="contentLength">The number of bytes to read from <paramref name="content"/>.</param>
    /// <param name="contentType">The MIME content type of the file.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>
    /// Success, a <c>Conflict</c> failure when an object already exists at the key, or a
    /// <c>ServiceUnavailable</c> failure when the store rejects the upload.
    /// </returns>
    Task<Result> CreateAsync(string key, Stream content, long contentLength, string contentType, CancellationToken ct);

    /// <summary>
    /// Downloads a file from the object store.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A Result containing the file data and content type, or failure if not found.</returns>
    Task<Result<FileDownloadOutput>> DownloadAsync(string key, CancellationToken ct);

    /// <summary>
    /// Deletes a file from the object store.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A Result indicating success or failure.</returns>
    Task<Result> DeleteAsync(string key, CancellationToken ct);

    /// <summary>
    /// Checks whether a file exists in the object store.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns><c>true</c> if the object exists; otherwise <c>false</c>.</returns>
    Task<bool> ExistsAsync(string key, CancellationToken ct);

    /// <summary>
    /// Lists every object whose key starts with <paramref name="prefix"/>, following
    /// continuation tokens until the listing is exhausted.
    /// </summary>
    /// <param name="prefix">The key prefix to list (e.g. <c>exam_papers/</c>).</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A Result containing all matching objects, or failure if the store could not be listed.</returns>
    Task<Result<IReadOnlyList<StoredObjectInfo>>> ListAsync(string prefix, CancellationToken ct);

    /// <summary>
    /// Opens a read stream over an object without buffering it into memory.
    /// The caller must dispose the returned <see cref="FileStreamOutput"/>.
    /// </summary>
    /// <param name="key">The object key (path) within the bucket.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A Result containing the open stream and metadata, or a <c>NotFound</c> failure if the object does not exist.</returns>
    Task<Result<FileStreamOutput>> OpenReadAsync(string key, CancellationToken ct);
}
