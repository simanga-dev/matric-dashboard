using System.Text;
using MatricDasbhoard.Application.Caching.Constants;
using MatricDasbhoard.Application.Features.Audit;
using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.FileStorage.Dtos;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Application.Identity;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Past paper upload validation, storage layout, overwrite safety, auditing, and cache invalidation.</summary>
public class PastPaperAdminServiceTests
{
    private const string Nov2025Folder = "exam_papers/2025 November NSC Examination Papers/";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%test content\n");
    private static readonly Guid UserId = Guid.NewGuid();

    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly HybridCache _cache = Substitute.For<HybridCache>();
    private readonly IAuditService _audit = Substitute.For<IAuditService>();
    private readonly IPastPaperThumbnailQueue _thumbnailQueue = Substitute.For<IPastPaperThumbnailQueue>();
    private readonly IPastPaperIndexQueue _indexQueue = Substitute.For<IPastPaperIndexQueue>();
    private readonly PastPaperAdminService _sut;
    private byte[]? _stored;

    public PastPaperAdminServiceTests()
    {
        var userContext = Substitute.For<IUserContext>();
        userContext.UserId.Returns(UserId);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero));

        ReturnsListing();
        _storage.CreateAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                // Read what would be sent to storage, from the stream's current position.
                using var copy = new MemoryStream();
                call.Arg<Stream>().CopyTo(copy);
                _stored = copy.ToArray();
                return Result.Success();
            });

        _sut = new PastPaperAdminService(_storage, _cache, _audit, userContext, _thumbnailQueue, _indexQueue, clock,
            NullLogger<PastPaperAdminService>.Instance);
    }

    private void ReturnsListing(params string[] keys) =>
        _storage.ListAsync(PastPaperKeyParser.KeyPrefix, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Success(
                keys.Select(k => new StoredObjectInfo(k, 100, null)).ToList()));

    private static UploadPastPaperInput Input(
        byte[]? content = null, string uploadedFileName = "Mathematics P1 Eng.pdf", string subject = "Mathematics",
        int year = 2025, PastPaperSession session = PastPaperSession.November, string? fileName = null)
    {
        var bytes = content ?? Pdf;
        return new UploadPastPaperInput(
            new MemoryStream(bytes), bytes.Length, uploadedFileName, subject, year, session, fileName);
    }

    private Task AssertAudited(string action) =>
        _audit.Received(1).LogAsync(
            action, UserId, "PastPaper", null, Arg.Any<string?>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task Upload_Valid_StoresPdfUnderCatalogLayoutAndReturnsPaper()
    {
        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        const string expectedKey = Nov2025Folder + "Mathematics/Mathematics P1 Eng Nov 2025.pdf";
        await _storage.Received(1).CreateAsync(
            expectedKey, Arg.Any<Stream>(), Pdf.Length, "application/pdf", Arg.Any<CancellationToken>());
        Assert.Equal(Pdf, _stored);

        var paper = result.Value;
        Assert.Equal(PastPaperId.FromKey(expectedKey), paper.Id);
        Assert.Equal("Mathematics P1 Eng Nov 2025", paper.Title);
        Assert.Equal("Mathematics", paper.Subject);
        Assert.Equal(2025, paper.Year);
        Assert.Equal(PastPaperSession.November, paper.Session);
        Assert.Equal(1, paper.PaperNumber);
        Assert.Equal(PastPaperKind.QuestionPaper, paper.Kind);
        Assert.Equal(PastPaperLanguage.English, paper.Language);
        Assert.Equal("pdf", paper.FileType);
        Assert.Equal(Pdf.Length, paper.SizeBytes);
        Assert.Null(paper.MemoId);
    }

    [Fact]
    public async Task Upload_Success_InvalidatesCatalogCacheAndAudits()
    {
        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        await _cache.Received(1).RemoveAsync(CacheKeys.PastPaperCatalog, Arg.Any<CancellationToken>());
        await AssertAudited(AuditActions.PastPaperUpload);
    }

    [Fact]
    public async Task Upload_TitleWithMatchingMarker_IsNotDuplicated()
    {
        var result = await _sut.UploadAsync(
            Input(fileName: "Mathematics P1 May-June 2025 MG", session: PastPaperSession.MayJune),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Mathematics P1 May-June 2025 MG", result.Value.Title);
        Assert.Equal(PastPaperKind.Memo, result.Value.Kind);
        await _storage.Received(1).CreateAsync(
            "exam_papers/2025 May_June NSC_SC Examination Papers/Mathematics/Mathematics P1 May-June 2025 MG.pdf",
            Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(PastPaperSession.FebMarch)]
    [InlineData(PastPaperSession.Exemplar)]
    [InlineData(PastPaperSession.CommonPaper)]
    public async Task Upload_EverySession_ParsesBackToRequestedMetadata(PastPaperSession session)
    {
        var result = await _sut.UploadAsync(Input(session: session, year: 2024), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(session, result.Value.Session);
        Assert.Equal(2024, result.Value.Year);
    }

    [Fact]
    public async Task Upload_SubjectMatchedCaseInsensitively_UsesCanonicalFolder()
    {
        var result = await _sut.UploadAsync(Input(subject: " physical sciences "), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Physical Sciences", result.Value.Subject);
        await _storage.Received(1).CreateAsync(
            Arg.Is<string>(k => k.StartsWith(Nov2025Folder + "Physical Sciences/", StringComparison.Ordinal)),
            Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_SanitizesExplicitFileName()
    {
        var result = await _sut.UploadAsync(Input(fileName: "../Maths‮ P2:final?"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Maths P2final Nov 2025", result.Value.Title);
    }

    [Theory]
    [InlineData("PK\u0003\u0004 not a pdf")]
    [InlineData("<html>%PDF-</html>")]
    [InlineData("")]
    public async Task Upload_InvalidPdfMagic_ReturnsValidationWithoutStoring(string content)
    {
        var result = await _sut.UploadAsync(Input(content: Encoding.ASCII.GetBytes(content)), CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.InvalidFile, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_NonPdfExtension_ReturnsValidation()
    {
        var result = await _sut.UploadAsync(Input(uploadedFileName: "paper.docx"), CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidFile, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_TooLarge_ReturnsValidation()
    {
        var input = Input() with { ContentLength = PastPaperUploadRules.MaxFileSizeBytes + 1 };

        var result = await _sut.UploadAsync(input, CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidFile, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_ContentLengthMismatch_ReturnsValidation()
    {
        var input = Input() with { ContentLength = Pdf.Length - 1 };

        var result = await _sut.UploadAsync(input, CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidFile, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_NonSeekableStream_ReturnsValidation()
    {
        var input = Input() with { Content = new NonSeekableStream(Pdf) };

        var result = await _sut.UploadAsync(input, CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidFile, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_StreamNotAtStart_SignatureCheckedAndFullContentStored()
    {
        var input = Input();
        input.Content.Position = 3;

        var result = await _sut.UploadAsync(input, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(Pdf, _stored);
    }

    [Fact]
    public async Task Upload_UnknownSubject_ReturnsValidation()
    {
        var result = await _sut.UploadAsync(Input(subject: "Astrology"), CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.InvalidSubject, result.Error);
        await AssertNothingStored();
    }

    [Theory]
    [InlineData(1999)]
    [InlineData(2028)]
    public async Task Upload_YearOutOfRange_ReturnsValidation(int year)
    {
        var result = await _sut.UploadAsync(Input(year: year), CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidYear, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_UndefinedSession_ReturnsValidation()
    {
        var result = await _sut.UploadAsync(Input(session: (PastPaperSession)42), CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidSession, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_FileNameEmptyAfterSanitizing_ReturnsValidation()
    {
        var result = await _sut.UploadAsync(Input(fileName: "<>|"), CancellationToken.None);

        Assert.Equal(ErrorMessages.PastPapers.InvalidFileName, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_TitleWithConflictingYear_ReturnsMetadataMismatch()
    {
        var result = await _sut.UploadAsync(Input(fileName: "Mathematics P1 Nov 2024"), CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.MetadataMismatch, result.Error);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Upload_DuplicateKeyInListing_ReturnsConflictWithoutWriting()
    {
        ReturnsListing(Nov2025Folder + "Mathematics/Mathematics P1 Eng Nov 2025.pdf");

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AlreadyExists, result.Error);
        await AssertNotCreated();
        await _cache.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await AssertAudited(AuditActions.PastPaperUploadConflict);
    }

    [Fact]
    public async Task Upload_DuplicateKeyDifferingOnlyInCase_ReturnsConflict()
    {
        ReturnsListing("exam_papers/2025 NOVEMBER NSC Examination Papers/mathematics/MATHEMATICS P1 ENG NOV 2025.PDF");

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.ErrorType);
        await AssertNotCreated();
    }

    [Fact]
    public async Task Upload_ListingFails_FailsClosedWithoutWriting()
    {
        _storage.ListAsync(PastPaperKeyParser.KeyPrefix, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Failure(
                ErrorMessages.FileStorage.ListFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.CatalogUnavailable, result.Error);
        await AssertNotCreated();
    }

    [Fact]
    public async Task Upload_ConditionalCreateRejected_ReturnsConflictAndAudits()
    {
        _storage.CreateAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Failure(ErrorMessages.FileStorage.AlreadyExists, ErrorType.Conflict));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AlreadyExists, result.Error);
        await _cache.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await AssertAudited(AuditActions.PastPaperUploadConflict);
    }

    [Fact]
    public async Task Upload_StorageFailure_ReturnsServiceUnavailableAndKeepsCache()
    {
        _storage.CreateAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Failure(ErrorMessages.FileStorage.UploadFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.UploadFailed, result.Error);
        await _cache.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _audit.DidNotReceive().LogAsync(
            Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_AuditFailureAfterStoring_StillSucceeds()
    {
        _audit.LogAsync(Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<Guid?>(),
                Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("audit store down")));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        await _cache.Received(1).RemoveAsync(CacheKeys.PastPaperCatalog, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_CacheInvalidationFailure_StillSucceedsAndAudits()
    {
        _cache.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromException(new InvalidOperationException("cache down")));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        await AssertAudited(AuditActions.PastPaperUpload);
    }

    [Fact]
    public async Task Upload_Success_QueuesThumbnailForStoredKey()
    {
        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _thumbnailQueue.Received(1).Enqueue(Nov2025Folder + "Mathematics/Mathematics P1 Eng Nov 2025.pdf");
    }

    [Fact]
    public async Task Upload_Success_QueuesTextIndexForStoredKey()
    {
        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _indexQueue.Received(1).Enqueue(Nov2025Folder + "Mathematics/Mathematics P1 Eng Nov 2025.pdf");
    }

    [Fact]
    public async Task Upload_IndexQueueThrows_StillSucceedsAndQueuesThumbnail()
    {
        _indexQueue.When(q => q.Enqueue(Arg.Any<string>()))
            .Do(_ => throw new InvalidOperationException("job storage down"));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _thumbnailQueue.Received(1).Enqueue(Arg.Any<string>());
        await AssertAudited(AuditActions.PastPaperUpload);
    }

    [Fact]
    public async Task Upload_ThumbnailQueueThrows_StillSucceedsAndAudits()
    {
        _thumbnailQueue.When(q => q.Enqueue(Arg.Any<string>()))
            .Do(_ => throw new InvalidOperationException("job storage down"));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        await _cache.Received(1).RemoveAsync(CacheKeys.PastPaperCatalog, Arg.Any<CancellationToken>());
        await AssertAudited(AuditActions.PastPaperUpload);
    }

    [Fact]
    public async Task Upload_Conflict_DoesNotQueueThumbnail()
    {
        ReturnsListing(Nov2025Folder + "Mathematics/Mathematics P1 Eng Nov 2025.pdf");

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.ErrorType);
        _thumbnailQueue.DidNotReceive().Enqueue(Arg.Any<string>());
        _indexQueue.DidNotReceive().Enqueue(Arg.Any<string>());
    }

    [Fact]
    public async Task Upload_StorageFailure_DoesNotQueueThumbnail()
    {
        _storage.CreateAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Failure(ErrorMessages.FileStorage.UploadFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.UploadAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        _thumbnailQueue.DidNotReceive().Enqueue(Arg.Any<string>());
        _indexQueue.DidNotReceive().Enqueue(Arg.Any<string>());
    }

    private async Task AssertNotCreated() =>
        await _storage.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<long>(),
            Arg.Any<string>(), Arg.Any<CancellationToken>());

    private async Task AssertNothingStored()
    {
        await _storage.DidNotReceive().ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await AssertNotCreated();
        await _cache.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>A read-only stream that cannot seek, like a raw network body.</summary>
    private sealed class NonSeekableStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }
}
