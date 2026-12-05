using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.FileStorage.Dtos;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Application.Features.PastPapers.Search;
using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Domain.Enums;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Indexes past paper text: reads the PDF from object storage, extracts its pages through
/// <see cref="IPdfTextExtractor"/> (an isolated child process), chunks them with <see cref="PastPaperTextChunker"/>,
/// and stores the chunks through <see cref="IPastPaperIndexRepository"/>.
/// <para>
/// Failure semantics mirror thumbnails: a permanent extraction failure (corrupt, encrypted, oversized, crash,
/// timeout) is recorded as <see cref="PastPaperIndexStatus.Failed"/> for the stored object's last-modified time,
/// so the backfill does not retry it until the object is replaced. A transient failure only records the attempt
/// time (<see cref="PastPaperIndexStatus.Pending"/> for a never-indexed paper), so the backfill retries it after
/// papers that were never attempted and cannot be starved by papers that keep failing.
/// </para>
/// </summary>
internal sealed class PastPaperIndexService(
    IFileStorageService fileStorageService,
    IPdfTextExtractor textExtractor,
    IPastPaperIndexRepository repository,
    TimeProvider timeProvider,
    ILogger<PastPaperIndexService> logger) : IPastPaperIndexService
{
    /// <inheritdoc />
    public async Task<Result<PastPaperIndexOutcome>> IndexAsync(
        string paperKey, bool force, CancellationToken cancellationToken)
    {
        if (!PastPaperThumbnailRules.IsValidPaperKey(paperKey))
        {
            logger.LogWarning("Index request rejected: key is not a valid past paper key");
            return Result<PastPaperIndexOutcome>.Failure(ErrorMessages.PastPapers.InvalidId, ErrorType.Validation);
        }

        if (!PastPaperThumbnailRules.IsPdfKey(paperKey))
        {
            logger.LogDebug("Skipping text index for '{Key}': not a PDF", paperKey);
            return Result<PastPaperIndexOutcome>.Success(PastPaperIndexOutcome.NotPdf);
        }

        // Listing the exact key yields the size and last-modified time that the open stream does not report.
        var listed = await fileStorageService.ListAsync(paperKey, cancellationToken);
        if (!listed.IsSuccess)
        {
            logger.LogError("Text index for '{Key}' not built: storage listing failed: {Error}", paperKey, listed.Error);
            return Result<PastPaperIndexOutcome>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        var stored = listed.Value.FirstOrDefault(o => string.Equals(o.Key, paperKey, StringComparison.Ordinal));
        if (stored is null)
        {
            logger.LogWarning("Text index for '{Key}' not built: the paper no longer exists", paperKey);
            return Result<PastPaperIndexOutcome>.Failure(ErrorMessages.PastPapers.NotFound, ErrorType.NotFound);
        }

        var state = await repository.FindStateAsync(PastPaperId.FromKey(paperKey), cancellationToken);
        if (!force && state is not null && state.IsCurrentFor(paperKey, stored.LastModified?.UtcDateTime))
        {
            return Result<PastPaperIndexOutcome>.Success(state.Status == PastPaperIndexStatus.Failed
                ? PastPaperIndexOutcome.PreviouslyFailed
                : PastPaperIndexOutcome.AlreadyIndexed);
        }

        return await ExtractAndStoreAsync(stored, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<PastPaperIndexBackfillOutput>> BackfillAsync(
        int batchSize, CancellationToken cancellationToken)
    {
        var listed = await fileStorageService.ListAsync(PastPaperKeyParser.KeyPrefix, cancellationToken);
        if (!listed.IsSuccess)
        {
            logger.LogError("Text index backfill aborted: listing papers failed: {Error}", listed.Error);
            return Result<PastPaperIndexBackfillOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        var papers = listed.Value
            .Where(o => PastPaperThumbnailRules.IsPdfKey(o.Key) && PastPaperThumbnailRules.IsValidPaperKey(o.Key))
            .GroupBy(o => PastPaperId.FromKey(o.Key), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var states = (await repository.GetStatesAsync(cancellationToken))
            .ToDictionary(s => s.PaperId, StringComparer.Ordinal);

        var gone = states.Keys.Where(id => !papers.ContainsKey(id)).ToList();
        var removed = 0;
        if (papers.Count == 0 && states.Count > 0)
        {
            // An empty listing next to a populated index is far more likely a wrong bucket, prefix, or credentials
            // than every paper being deleted, so the index is kept.
            logger.LogWarning(
                "Text index backfill: storage listed no papers but {Count} papers are indexed; skipping removal",
                states.Count);
        }
        else if (gone.Count > 0)
        {
            var removal = await repository.RemoveAsync(gone, cancellationToken);
            if (removal.IsSuccess)
            {
                removed = removal.Value;
            }
            else
            {
                logger.LogWarning("Text index backfill: removing {Count} stale papers failed: {Error}",
                    gone.Count, removal.Error);
            }
        }

        var pending = new List<StoredObjectInfo>();
        var skipped = 0;
        foreach (var (paperId, paper) in papers)
        {
            if (states.TryGetValue(paperId, out var state) && state.IsCurrentFor(paper.Key, paper.LastModified?.UtcDateTime))
            {
                skipped++;
            }
            else
            {
                pending.Add(paper);
            }
        }

        int indexed = 0, failed = 0, attempted = 0;
        // Never-attempted papers first, then the oldest attempts, so papers that keep failing transiently go to
        // the back of the queue instead of taking every batch.
        var batch = pending
            .OrderBy(p => states.TryGetValue(PastPaperId.FromKey(p.Key), out var state) ? state.IndexedAt : DateTime.MinValue)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(Math.Max(0, batchSize));
        foreach (var paper in batch)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Cancelled();
            }

            attempted++;
            try
            {
                var result = await ExtractAndStoreAsync(paper, cancellationToken);
                if (result.IsSuccess)
                {
                    indexed++;
                }
                else
                {
                    failed++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Cancelled();
            }
            catch (Exception ex)
            {
                // One bad paper (or a bug) must not stop the rest of the run.
                failed++;
                logger.LogError(ex, "Text index backfill: unexpected error for '{Key}'", paper.Key);
                await RecordAttemptAsync(PastPaperId.FromKey(paper.Key), paper.Key, cancellationToken);
            }
        }

        var output = new PastPaperIndexBackfillOutput(
            indexed, skipped, failed, removed, pending.Count - attempted, Cancelled: false);
        logger.LogInformation(
            "Text index backfill finished: {Indexed} indexed, {Skipped} skipped, {Failed} failed, {Removed} removed, {Remaining} remaining",
            output.Indexed, output.Skipped, output.Failed, output.Removed, output.Remaining);
        return Result<PastPaperIndexBackfillOutput>.Success(output);

        Result<PastPaperIndexBackfillOutput> Cancelled()
        {
            logger.LogWarning("Text index backfill cancelled: {Indexed} indexed, {Failed} failed", indexed, failed);
            return Result<PastPaperIndexBackfillOutput>.Success(new PastPaperIndexBackfillOutput(
                indexed, skipped, failed, removed, pending.Count - attempted, Cancelled: true));
        }
    }

    /// <summary>
    /// Streams the PDF into the extractor, chunks the pages, and stores them. A permanent failure (including an
    /// object above the upload size limit, which is never downloaded) is recorded; transient failures are not.
    /// </summary>
    private async Task<Result<PastPaperIndexOutcome>> ExtractAndStoreAsync(
        StoredObjectInfo stored, CancellationToken cancellationToken)
    {
        var paperKey = stored.Key;
        var paperId = PastPaperId.FromKey(paperKey);
        var lastModified = stored.LastModified?.UtcDateTime;

        if (stored.Size > PastPaperUploadRules.MaxFileSizeBytes)
        {
            logger.LogWarning("Text index for '{Key}' not built: {Size} bytes exceeds the limit", paperKey, stored.Size);
            return await RecordFailureAsync(paperId, paperKey, lastModified, cancellationToken);
        }

        Result<IReadOnlyList<PdfPageText>> extracted;
        var opened = await fileStorageService.OpenReadAsync(paperKey, cancellationToken);
        if (!opened.IsSuccess)
        {
            if (opened.ErrorType == ErrorType.NotFound)
            {
                logger.LogWarning("Text index for '{Key}' not built: the paper no longer exists", paperKey);
                return Result<PastPaperIndexOutcome>.Failure(ErrorMessages.PastPapers.NotFound, ErrorType.NotFound);
            }

            logger.LogError("Text index for '{Key}' not built: opening the paper failed: {Error}", paperKey, opened.Error);
            await RecordAttemptAsync(paperId, paperKey, cancellationToken);
            return Result<PastPaperIndexOutcome>.Failure(
                ErrorMessages.PastPapers.TextExtractionUnavailable, ErrorType.ServiceUnavailable);
        }

        await using (opened.Value)
        {
            extracted = await textExtractor.ExtractPagesAsync(opened.Value.Content, cancellationToken);
        }

        if (!extracted.IsSuccess)
        {
            var errorType = extracted.ErrorType ?? ErrorType.Validation;
            logger.LogWarning("Text index for '{Key}' not built: extraction failed ({ErrorType})", paperKey, errorType);
            if (errorType == ErrorType.Validation)
            {
                return await RecordFailureAsync(paperId, paperKey, lastModified, cancellationToken);
            }

            await RecordAttemptAsync(paperId, paperKey, cancellationToken);
            return Result<PastPaperIndexOutcome>.Failure(
                extracted.Error ?? ErrorMessages.PastPapers.TextExtractionUnavailable, errorType);
        }

        var chunks = PastPaperTextChunker.Chunk(extracted.Value);
        var saved = await repository.SaveIndexedAsync(paperId, paperKey, lastModified, extracted.Value.Count, chunks,
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        if (!saved.IsSuccess)
        {
            await RecordAttemptAsync(paperId, paperKey, cancellationToken);
            return Result<PastPaperIndexOutcome>.Failure(
                saved.Error ?? ErrorMessages.PastPapers.IndexStorageFailed, ErrorType.ServiceUnavailable);
        }

        logger.LogInformation("Indexed text for '{Key}': {Pages} pages, {Chunks} chunks",
            paperKey, extracted.Value.Count, chunks.Count);
        return Result<PastPaperIndexOutcome>.Success(PastPaperIndexOutcome.Indexed);
    }

    /// <summary>
    /// Records a transiently failed attempt so the backfill retries the paper after others. Best effort: a
    /// database failure here is logged by the repository and otherwise ignored.
    /// </summary>
    private async Task RecordAttemptAsync(string paperId, string paperKey, CancellationToken cancellationToken)
    {
        var recorded = await repository.SaveAttemptAsync(
            paperId, paperKey, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        if (!recorded.IsSuccess)
        {
            logger.LogWarning("Could not record the text index attempt for '{Key}'", paperKey);
        }
    }

    /// <summary>
    /// Records a permanent failure and returns it. When the failure cannot be recorded the next run simply
    /// tries again, so a database error here only downgrades the result to transient.
    /// </summary>
    private async Task<Result<PastPaperIndexOutcome>> RecordFailureAsync(
        string paperId, string paperKey, DateTime? lastModified, CancellationToken cancellationToken)
    {
        var recorded = await repository.SaveFailedAsync(
            paperId, paperKey, lastModified, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        return recorded.IsSuccess
            ? Result<PastPaperIndexOutcome>.Failure(ErrorMessages.PastPapers.TextExtractionFailed, ErrorType.Validation)
            : Result<PastPaperIndexOutcome>.Failure(
                recorded.Error ?? ErrorMessages.PastPapers.IndexStorageFailed, ErrorType.ServiceUnavailable);
    }
}
