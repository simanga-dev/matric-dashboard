using System.Text.Json;
using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Generates past paper thumbnails: opens the PDF from object storage, renders page one through
/// <see cref="IPdfThumbnailRenderer"/>, and stores the WebP at <see cref="PastPaperThumbnailRules.KeyFor"/>.
/// <para>
/// A permanent render failure leaves a small JSON marker at <see cref="PastPaperThumbnailRules.FailureMarkerKeyFor"/>
/// so the daily backfill does not re-render the same bad PDF forever; <c>force</c> ignores it and a successful
/// render deletes it. The backfill processes documents strictly one at a time.
/// </para>
/// </summary>
internal sealed class PastPaperThumbnailService(
    IFileStorageService fileStorageService,
    IPdfThumbnailRenderer renderer,
    TimeProvider timeProvider,
    ILogger<PastPaperThumbnailService> logger) : IPastPaperThumbnailService
{
    /// <inheritdoc />
    public async Task<Result<PastPaperThumbnailOutcome>> GenerateAsync(
        string paperKey, bool force, CancellationToken cancellationToken)
    {
        if (!PastPaperThumbnailRules.IsValidPaperKey(paperKey))
        {
            logger.LogWarning("Thumbnail request rejected: key is not a valid past paper key");
            return Result<PastPaperThumbnailOutcome>.Failure(ErrorMessages.PastPapers.InvalidId, ErrorType.Validation);
        }

        if (!PastPaperThumbnailRules.IsPdfKey(paperKey))
        {
            logger.LogDebug("Skipping thumbnail for '{Key}': not a PDF", paperKey);
            return Result<PastPaperThumbnailOutcome>.Success(PastPaperThumbnailOutcome.NotPdf);
        }

        var thumbnailKey = PastPaperThumbnailRules.KeyFor(paperKey);
        if (!force)
        {
            if (await fileStorageService.ExistsAsync(thumbnailKey, cancellationToken))
            {
                logger.LogDebug("Skipping thumbnail for '{Key}': thumbnail already exists", paperKey);
                return Result<PastPaperThumbnailOutcome>.Success(PastPaperThumbnailOutcome.AlreadyExists);
            }

            if (await fileStorageService.ExistsAsync(
                    PastPaperThumbnailRules.FailureMarkerKeyFor(paperKey), cancellationToken))
            {
                logger.LogInformation("Skipping thumbnail for '{Key}': an earlier attempt failed permanently", paperKey);
                return Result<PastPaperThumbnailOutcome>.Success(PastPaperThumbnailOutcome.PreviouslyFailed);
            }
        }

        return await RenderAndStoreAsync(paperKey, thumbnailKey, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<PastPaperThumbnailBackfillOutput>> BackfillMissingAsync(
        CancellationToken cancellationToken)
    {
        var papers = await fileStorageService.ListAsync(PastPaperKeyParser.KeyPrefix, cancellationToken);
        if (!papers.IsSuccess)
        {
            logger.LogError("Thumbnail backfill aborted: listing papers failed: {Error}", papers.Error);
            return Result<PastPaperThumbnailBackfillOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        // One listing covers both thumbnails and failure markers.
        var thumbnails = await fileStorageService.ListAsync(
            PastPaperThumbnailRules.KeyPrefix + PastPaperKeyParser.KeyPrefix, cancellationToken);
        if (!thumbnails.IsSuccess)
        {
            logger.LogError("Thumbnail backfill aborted: listing thumbnails failed: {Error}", thumbnails.Error);
            return Result<PastPaperThumbnailBackfillOutput>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }

        var existing = thumbnails.Value.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        int generated = 0, skipped = 0, failed = 0;

        foreach (var paper in papers.Value.Where(p => PastPaperThumbnailRules.IsPdfKey(p.Key)))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Cancelled(generated, skipped, failed);
            }

            if (ShouldSkip(paper.Key, paper.Size, existing))
            {
                skipped++;
                continue;
            }

            try
            {
                var result = await RenderAndStoreAsync(
                    paper.Key, PastPaperThumbnailRules.KeyFor(paper.Key), cancellationToken);
                if (result.IsSuccess)
                {
                    generated++;
                }
                else
                {
                    failed++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Cancelled(generated, skipped, failed);
            }
            catch (Exception ex)
            {
                // One bad paper (or a bug) must not stop the rest of the run.
                failed++;
                logger.LogError(ex, "Thumbnail backfill: unexpected error for '{Key}'", paper.Key);
            }
        }

        logger.LogInformation(
            "Thumbnail backfill finished: {Generated} generated, {Skipped} skipped, {Failed} failed",
            generated, skipped, failed);
        return Result<PastPaperThumbnailBackfillOutput>.Success(
            new PastPaperThumbnailBackfillOutput(generated, skipped, failed, Cancelled: false));
    }

    /// <summary>
    /// Returns whether the backfill should leave a listed PDF alone: it already has a thumbnail or a failure
    /// marker, its key is not a valid catalog key, or it exceeds the upload size limit (never downloaded).
    /// </summary>
    private bool ShouldSkip(string paperKey, long size, HashSet<string> existing)
    {
        if (existing.Contains(PastPaperThumbnailRules.KeyFor(paperKey))
            || existing.Contains(PastPaperThumbnailRules.FailureMarkerKeyFor(paperKey)))
        {
            return true;
        }

        if (!PastPaperThumbnailRules.IsValidPaperKey(paperKey))
        {
            logger.LogDebug("Thumbnail backfill: skipping '{Key}': not a valid catalog key", paperKey);
            return true;
        }

        if (size > PastPaperUploadRules.MaxFileSizeBytes)
        {
            logger.LogWarning("Thumbnail backfill: skipping '{Key}': {Size} bytes exceeds the limit", paperKey, size);
            return true;
        }

        return false;
    }

    private Result<PastPaperThumbnailBackfillOutput> Cancelled(int generated, int skipped, int failed)
    {
        logger.LogWarning(
            "Thumbnail backfill cancelled: {Generated} generated, {Skipped} skipped, {Failed} failed",
            generated, skipped, failed);
        return Result<PastPaperThumbnailBackfillOutput>.Success(
            new PastPaperThumbnailBackfillOutput(generated, skipped, failed, Cancelled: true));
    }

    /// <summary>
    /// Streams the PDF from storage into the renderer and uploads the resulting WebP. A permanent render
    /// failure writes the failure marker; a success removes any stale marker.
    /// </summary>
    private async Task<Result<PastPaperThumbnailOutcome>> RenderAndStoreAsync(
        string paperKey, string thumbnailKey, CancellationToken cancellationToken)
    {
        Result<byte[]> rendered;
        var opened = await fileStorageService.OpenReadAsync(paperKey, cancellationToken);
        if (!opened.IsSuccess)
        {
            if (opened.ErrorType == ErrorType.NotFound)
            {
                logger.LogWarning("Thumbnail for '{Key}' not generated: the paper no longer exists", paperKey);
                return Result<PastPaperThumbnailOutcome>.Failure(ErrorMessages.PastPapers.NotFound, ErrorType.NotFound);
            }

            logger.LogError("Thumbnail for '{Key}' not generated: opening the paper failed: {Error}",
                paperKey, opened.Error);
            return Result<PastPaperThumbnailOutcome>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }

        await using (opened.Value)
        {
            rendered = await renderer.RenderFirstPageAsync(opened.Value.Content, cancellationToken);
        }

        if (!rendered.IsSuccess)
        {
            // Validation (corrupt, encrypted, empty, oversized, crash, timeout) is permanent; ServiceUnavailable
            // (renderer or temp storage unavailable) is transient and leaves no marker.
            var errorType = rendered.ErrorType ?? ErrorType.Validation;
            var error = rendered.Error ?? ErrorMessages.PastPapers.ThumbnailRenderFailed;
            logger.LogWarning("Thumbnail for '{Key}' not generated: rendering failed ({ErrorType}): {Error}",
                paperKey, errorType, error);
            if (errorType == ErrorType.Validation)
            {
                await WriteFailureMarkerAsync(paperKey, error, cancellationToken);
            }

            return Result<PastPaperThumbnailOutcome>.Failure(error, errorType);
        }

        var uploaded = await fileStorageService.UploadAsync(
            thumbnailKey, rendered.Value, PastPaperThumbnailRules.ContentType, cancellationToken);
        if (!uploaded.IsSuccess)
        {
            logger.LogError("Thumbnail for '{Key}' not generated: upload failed: {Error}", paperKey, uploaded.Error);
            return Result<PastPaperThumbnailOutcome>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }

        await DeleteFailureMarkerAsync(paperKey, cancellationToken);
        logger.LogInformation("Generated thumbnail for '{Key}' ({Size} bytes)", paperKey, rendered.Value.Length);
        return Result<PastPaperThumbnailOutcome>.Success(PastPaperThumbnailOutcome.Generated);
    }

    /// <summary>
    /// Records a permanent failure. A marker that cannot be written only means the backfill tries again
    /// tomorrow, so the error is logged rather than surfaced.
    /// </summary>
    private async Task WriteFailureMarkerAsync(string paperKey, string reason, CancellationToken cancellationToken)
    {
        var marker = JsonSerializer.SerializeToUtf8Bytes(new
        {
            reason,
            failedAt = timeProvider.GetUtcNow()
        });

        var written = await fileStorageService.UploadAsync(
            PastPaperThumbnailRules.FailureMarkerKeyFor(paperKey), marker,
            PastPaperThumbnailRules.FailureMarkerContentType, cancellationToken);
        if (!written.IsSuccess)
        {
            logger.LogWarning("Failed to write thumbnail failure marker for '{Key}': {Error}", paperKey, written.Error);
        }
    }

    /// <summary>
    /// Removes a stale failure marker after a successful render. Deleting a missing object succeeds, and a
    /// failure is only logged: the thumbnail exists, which takes precedence over the marker.
    /// </summary>
    private async Task DeleteFailureMarkerAsync(string paperKey, CancellationToken cancellationToken)
    {
        var deleted = await fileStorageService.DeleteAsync(
            PastPaperThumbnailRules.FailureMarkerKeyFor(paperKey), cancellationToken);
        if (!deleted.IsSuccess)
        {
            logger.LogWarning("Failed to delete thumbnail failure marker for '{Key}': {Error}", paperKey, deleted.Error);
        }
    }
}
