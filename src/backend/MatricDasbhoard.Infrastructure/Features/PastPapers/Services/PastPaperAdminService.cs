using System.Globalization;
using System.Text.Json;
using MatricDasbhoard.Application.Caching.Constants;
using MatricDasbhoard.Application.Features.Audit;
using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Application.Identity;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Adds PDF past papers to object storage under the <see cref="PastPaperKeyParser.KeyPrefix"/> layout and
/// invalidates the cached catalog. Every rule enforced by the request validator is re-checked here, so the
/// service is safe to call from any entry point. Existing objects are never overwritten: a fresh storage
/// listing rejects case-insensitive duplicates early, and the write itself is a conditional create.
/// After a successful upload, thumbnail generation and text indexing are queued in the background; until they
/// complete the thumbnail endpoint returns 404 and the paper is missing from content search.
/// </summary>
internal sealed class PastPaperAdminService(
    IFileStorageService fileStorageService,
    HybridCache hybridCache,
    IAuditService auditService,
    IUserContext userContext,
    IPastPaperThumbnailQueue thumbnailQueue,
    IPastPaperIndexQueue indexQueue,
    TimeProvider timeProvider,
    ILogger<PastPaperAdminService> logger) : IPastPaperAdminService
{
    /// <inheritdoc />
    public async Task<Result<PastPaperOutput>> UploadAsync(
        UploadPastPaperInput input, CancellationToken cancellationToken)
    {
        if (!await HasValidPdfContentAsync(input, cancellationToken))
        {
            logger.LogWarning(
                "Past paper upload by user '{UserId}' rejected: not a PDF within limits ({Size} bytes)",
                userContext.UserId, input.ContentLength);
            return Result<PastPaperOutput>.Failure(ErrorMessages.PastPapers.InvalidFile, ErrorType.Validation);
        }

        var validated = ValidateMetadata(input);
        if (!validated.IsSuccess)
        {
            return Result<PastPaperOutput>.Failure(
                validated.Error ?? ErrorMessages.PastPapers.InvalidFile, ErrorType.Validation);
        }

        var paper = validated.Value;

        // Fail closed: when storage cannot be listed, duplicates cannot be ruled out, so nothing is written.
        var listed = await fileStorageService.ListAsync(PastPaperKeyParser.KeyPrefix, cancellationToken);
        if (!listed.IsSuccess)
        {
            logger.LogError("Past paper upload by user '{UserId}' aborted: storage listing failed: {Error}",
                userContext.UserId, listed.Error);
            return Result<PastPaperOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        var existing = listed.Value.FirstOrDefault(
            o => string.Equals(o.Key, paper.Key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return await ConflictAsync(paper, existing.Key, "listing");
        }

        // Conditional create (If-None-Match: *) closes the race between the listing and the write.
        var created = await fileStorageService.CreateAsync(
            paper.Key, input.Content, input.ContentLength, PastPaperUploadRules.ContentType, cancellationToken);
        if (!created.IsSuccess)
        {
            if (created.ErrorType == ErrorType.Conflict)
            {
                return await ConflictAsync(paper, paper.Key, "conditional-create");
            }

            logger.LogError("Past paper upload by user '{UserId}' to key '{Key}' failed: {Error}",
                userContext.UserId, paper.Key, created.Error);
            return Result<PastPaperOutput>.Failure(
                ErrorMessages.PastPapers.UploadFailed, ErrorType.ServiceUnavailable);
        }

        logger.LogInformation(
            "User '{UserId}' uploaded past paper '{PaperId}' to key '{Key}' ({Size} bytes)",
            userContext.UserId, paper.Id, paper.Key, paper.SizeBytes);

        // The object is stored: from here on nothing may turn the request into a failure, and a client
        // disconnect must not skip cache invalidation, the audit record, or the background jobs.
        await InvalidateCatalogAsync();
        await AuditSafeAsync(AuditActions.PastPaperUpload, paper, reason: null);
        EnqueueThumbnailSafe(paper);
        EnqueueIndexSafe(paper);

        return Result<PastPaperOutput>.Success(new PastPaperOutput(
            paper.Id, paper.Title, paper.Subject, paper.Year, paper.Session, paper.Grade, paper.PaperNumber,
            paper.Kind, paper.Language, paper.Variant, paper.FileType, paper.SizeBytes, MemoId: null));
    }

    /// <summary>
    /// Checks the size, extension, and <c>%PDF-</c> signature, then rewinds the stream for the upload.
    /// Non-seekable streams are rejected because the signature check would consume the content.
    /// </summary>
    private static async Task<bool> HasValidPdfContentAsync(
        UploadPastPaperInput input, CancellationToken cancellationToken)
    {
        if (input.ContentLength is <= 0 or > PastPaperUploadRules.MaxFileSizeBytes
            || !PastPaperUploadRules.HasPdfExtension(input.UploadedFileName)
            || !input.Content.CanSeek
            || input.Content.Length != input.ContentLength)
        {
            return false;
        }

        var header = new byte[PastPaperUploadRules.SignatureLength];
        input.Content.Position = 0;
        var read = await input.Content.ReadAtLeastAsync(
            header, header.Length, throwOnEndOfStream: false, cancellationToken);
        input.Content.Position = 0;

        return PastPaperUploadRules.HasPdfSignature(header.AsSpan(0, read));
    }

    /// <summary>
    /// Checks the session, year, subject, and filename, builds the storage key, and verifies that the
    /// catalog parser reads the key back as the requested subject, year, and session.
    /// </summary>
    private Result<ParsedPastPaper> ValidateMetadata(UploadPastPaperInput input)
    {
        if (!Enum.IsDefined(input.Session))
        {
            return Result<ParsedPastPaper>.Failure(ErrorMessages.PastPapers.InvalidSession);
        }

        if (input.Year < PastPaperUploadRules.MinYear
            || input.Year > PastPaperUploadRules.MaxYear(timeProvider.GetUtcNow()))
        {
            return Result<ParsedPastPaper>.Failure(ErrorMessages.PastPapers.InvalidYear);
        }

        var subject = PastPaperKeyParser.Subjects.FirstOrDefault(
            s => string.Equals(s, input.Subject.Trim(), StringComparison.OrdinalIgnoreCase));
        if (subject is null)
        {
            return Result<ParsedPastPaper>.Failure(ErrorMessages.PastPapers.InvalidSubject);
        }

        var name = PastPaperUploadRules.ResolveFileName(input.FileName, input.UploadedFileName);
        if (name.Length == 0)
        {
            return Result<ParsedPastPaper>.Failure(ErrorMessages.PastPapers.InvalidFileName);
        }

        var paper = ParseAs(subject, input.Year, input.Session, name, input.ContentLength);
        var yearText = input.Year.ToString(CultureInfo.InvariantCulture);
        if (paper is null || !paper.Title.Contains(yearText, StringComparison.Ordinal))
        {
            // The title does not identify its sitting: append the session and year marker.
            var marked = $"{name} {PastPaperUploadRules.SessionMarker(input.Year, input.Session)}";
            paper = ParseAs(subject, input.Year, input.Session, marked, input.ContentLength);
        }

        if (paper is null)
        {
            logger.LogWarning(
                "Past paper upload by user '{UserId}' rejected: name '{Name}' conflicts with {Subject} {Year} {Session}",
                userContext.UserId, name, subject, input.Year, input.Session);
            return Result<ParsedPastPaper>.Failure(ErrorMessages.PastPapers.MetadataMismatch);
        }

        return Result<ParsedPastPaper>.Success(paper);
    }

    /// <summary>
    /// Builds the key for <paramref name="title"/> and parses it, returning the parsed paper only when the
    /// parser derives exactly the requested subject, year, and session.
    /// </summary>
    private static ParsedPastPaper? ParseAs(
        string subject, int year, PastPaperSession session, string title, long sizeBytes)
    {
        var key = PastPaperUploadRules.BuildKey(subject, year, session, title);
        var parsed = PastPaperKeyParser.Parse(key, sizeBytes);

        return parsed is not null && parsed.Subject == subject && parsed.Year == year && parsed.Session == session
            ? parsed
            : null;
    }

    /// <summary>
    /// Logs and audits a rejected duplicate, then returns the <c>Conflict</c> failure.
    /// </summary>
    private async Task<Result<PastPaperOutput>> ConflictAsync(ParsedPastPaper paper, string existingKey, string reason)
    {
        logger.LogWarning(
            "Past paper upload by user '{UserId}' rejected ({Reason}): key '{Key}' collides with existing '{ExistingKey}'",
            userContext.UserId, reason, paper.Key, existingKey);
        await AuditSafeAsync(AuditActions.PastPaperUploadConflict, paper, reason);
        return Result<PastPaperOutput>.Failure(ErrorMessages.PastPapers.AlreadyExists, ErrorType.Conflict);
    }

    /// <summary>
    /// Removes the cached catalog so the next read re-lists storage. A failure only delays visibility
    /// until the cache expires, so it is logged rather than surfaced.
    /// </summary>
    private async Task InvalidateCatalogAsync()
    {
        try
        {
            await hybridCache.RemoveAsync(CacheKeys.PastPaperCatalog, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to invalidate the past paper catalog cache after an upload");
        }
    }

    /// <summary>
    /// Queues thumbnail generation for the stored paper. A failure only leaves the paper without a thumbnail
    /// until the daily backfill runs, so it is logged rather than surfaced.
    /// </summary>
    private void EnqueueThumbnailSafe(ParsedPastPaper paper)
    {
        try
        {
            thumbnailQueue.Enqueue(paper.Key);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to queue thumbnail generation for past paper '{PaperId}'", paper.Id);
        }
    }

    /// <summary>
    /// Queues text indexing for the stored paper. A failure only leaves the paper out of content search until
    /// the hourly index backfill runs, so it is logged rather than surfaced.
    /// </summary>
    private void EnqueueIndexSafe(ParsedPastPaper paper)
    {
        try
        {
            indexQueue.Enqueue(paper.Key);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to queue text indexing for past paper '{PaperId}'", paper.Id);
        }
    }

    /// <summary>
    /// Writes an audit record without letting an audit failure change the outcome of the request.
    /// </summary>
    private async Task AuditSafeAsync(string action, ParsedPastPaper paper, string? reason)
    {
        try
        {
            await auditService.LogAsync(
                action,
                userId: userContext.UserId,
                targetEntityType: "PastPaper",
                metadata: JsonSerializer.Serialize(new
                {
                    paperId = paper.Id,
                    subject = paper.Subject,
                    year = paper.Year,
                    session = paper.Session.ToString(),
                    title = paper.Title,
                    sizeBytes = paper.SizeBytes,
                    reason
                }),
                ct: CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write audit record '{Action}' for past paper '{PaperId}'",
                action, paper.Id);
        }
    }
}
