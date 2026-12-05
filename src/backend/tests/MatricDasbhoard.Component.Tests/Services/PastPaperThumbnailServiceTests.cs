using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.FileStorage.Dtos;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Thumbnail generation for single papers and the missing-thumbnail backfill.</summary>
public class PastPaperThumbnailServiceTests
{
    private const string PaperKey = "exam_papers/2025 November NSC Examination Papers/Mathematics/Maths P1 Nov 2025.pdf";
    private const string ThumbnailKey = "thumbnails/" + PaperKey + ".webp";
    private const string MarkerKey = "thumbnails/" + PaperKey + ".failed";
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 3, 30, 0, TimeSpan.Zero);
    private static readonly byte[] WebP = [0x52, 0x49, 0x46, 0x46, 0x01, 0x02];

    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly IPdfThumbnailRenderer _renderer = Substitute.For<IPdfThumbnailRenderer>();
    private readonly PastPaperThumbnailService _sut;

    public PastPaperThumbnailServiceTests()
    {
        _storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result<FileStreamOutput>.Success(
                new FileStreamOutput(new MemoryStream([1, 2, 3]), "application/pdf", 3)));
        _storage.UploadAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
        _storage.DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Success(WebP));

        _sut = new PastPaperThumbnailService(_storage, _renderer, new FakeTimeProvider(Now),
            NullLogger<PastPaperThumbnailService>.Instance);
    }

    private void ReturnsListing(string prefix, params string[] keys) =>
        _storage.ListAsync(prefix, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Success(
                keys.Select(k => new StoredObjectInfo(k, 100, null)).ToList()));

    [Fact]
    public void ThumbnailKey_MatchesTheKeyTheThumbnailEndpointReads() =>
        Assert.Equal(ThumbnailKey, PastPaperThumbnailRules.KeyFor(PaperKey));

    [Fact]
    public async Task Generate_MissingThumbnail_RendersAndUploadsWebP()
    {
        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(PastPaperThumbnailOutcome.Generated, result.Value);
        await _storage.Received(1).OpenReadAsync(PaperKey, Arg.Any<CancellationToken>());
        await _storage.Received(1).UploadAsync(ThumbnailKey, WebP, "image/webp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_ThumbnailExists_SkipsWithoutOpeningPdf()
    {
        _storage.ExistsAsync(ThumbnailKey, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(PastPaperThumbnailOutcome.AlreadyExists, result.Value);
        await _storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().UploadAsync(
            Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_ThumbnailExistsWithForce_Regenerates()
    {
        _storage.ExistsAsync(ThumbnailKey, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.GenerateAsync(PaperKey, force: true, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(PastPaperThumbnailOutcome.Generated, result.Value);
        await _storage.DidNotReceive().ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _storage.Received(1).UploadAsync(ThumbnailKey, WebP, "image/webp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_CatalogKeyThatIsNotPdf_SkipsWithoutTouchingStorage()
    {
        var result = await _sut.GenerateAsync(
            "exam_papers/2025 November NSC Examination Papers/Mathematics/Answer Book.docx", force: true,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(PastPaperThumbnailOutcome.NotPdf, result.Value);
        Assert.Empty(_storage.ReceivedCalls());
        Assert.Empty(_renderer.ReceivedCalls());
    }

    [Theory]
    [InlineData("avatars/user.pdf")]
    [InlineData("thumbnails/exam_papers/2025 November NSC Examination Papers/Mathematics/x.pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers/../Mathematics/x.pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/..pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers//Mathematics/x.pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics\\x.pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/x\u0000.pdf")]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/x\n.pdf")]
    [InlineData("exam_papers/x.pdf")]
    [InlineData("")]
    public async Task Generate_InvalidKey_ReturnsValidationWithoutTouchingStorage(string key)
    {
        var result = await _sut.GenerateAsync(key, force: true, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.InvalidId, result.Error);
        Assert.Empty(_storage.ReceivedCalls());
        Assert.Empty(_renderer.ReceivedCalls());
    }

    [Fact]
    public async Task Generate_FailureMarkerExists_SkipsWithoutRendering()
    {
        _storage.ExistsAsync(MarkerKey, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(PastPaperThumbnailOutcome.PreviouslyFailed, result.Value);
        Assert.Empty(_renderer.ReceivedCalls());
    }

    [Fact]
    public async Task Generate_FailureMarkerExistsWithForce_RendersAndDeletesMarker()
    {
        _storage.ExistsAsync(MarkerKey, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.GenerateAsync(PaperKey, force: true, CancellationToken.None);

        Assert.Equal(PastPaperThumbnailOutcome.Generated, result.Value);
        await _storage.Received(1).DeleteAsync(MarkerKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_PermanentRenderFailure_WritesMarkerWithReasonAndTimestamp()
    {
        byte[]? marker = null;
        _storage.UploadAsync(MarkerKey, Arg.Do<byte[]>(b => marker = b), "application/json", Arg.Any<CancellationToken>())
            .Returns(Result.Success());
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.NotNull(marker);
        using var json = System.Text.Json.JsonDocument.Parse(marker);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailRenderFailed, json.RootElement.GetProperty("reason").GetString());
        Assert.Equal(Now, json.RootElement.GetProperty("failedAt").GetDateTimeOffset());
        await _storage.DidNotReceive().UploadAsync(ThumbnailKey, Arg.Any<byte[]>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_TransientRenderFailure_WritesNoMarker()
    {
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable));

        await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        await _storage.DidNotReceive().UploadAsync(
            Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_MarkerWriteFails_StillReturnsPermanentFailure()
    {
        _storage.UploadAsync(MarkerKey, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(ErrorMessages.FileStorage.UploadFailed));
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
    }

    [Fact]
    public async Task Generate_Success_DeletesStaleMarker()
    {
        await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        await _storage.Received(1).DeleteAsync(MarkerKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_UppercasePdfExtension_IsRendered()
    {
        const string key = "exam_papers/2025 November NSC Examination Papers/Mathematics/MATHS P1.PDF";

        var result = await _sut.GenerateAsync(key, force: false, CancellationToken.None);

        Assert.Equal(PastPaperThumbnailOutcome.Generated, result.Value);
        await _storage.Received(1).UploadAsync(
            PastPaperThumbnailRules.KeyFor(key), WebP, "image/webp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_RenderFailure_ReturnsPermanentValidationFailureWithoutThumbnail()
    {
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailRenderFailed, result.Error);
        await _storage.DidNotReceive().UploadAsync(
            ThumbnailKey, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_TransientRenderFailure_KeepsServiceUnavailableSoTheJobRetries()
    {
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<byte[]>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        await _storage.DidNotReceive().UploadAsync(
            Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_PaperMissing_ReturnsNotFound()
    {
        _storage.OpenReadAsync(PaperKey, Arg.Any<CancellationToken>())
            .Returns(Result<FileStreamOutput>.Failure(ErrorMessages.FileStorage.ReadFailed, ErrorType.NotFound));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.ErrorType);
        Assert.Empty(_renderer.ReceivedCalls());
    }

    [Fact]
    public async Task Generate_OpenFails_ReturnsTransientServiceUnavailable()
    {
        _storage.OpenReadAsync(PaperKey, Arg.Any<CancellationToken>())
            .Returns(Result<FileStreamOutput>.Failure(ErrorMessages.FileStorage.ReadFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailStorageFailed, result.Error);
    }

    [Fact]
    public async Task Generate_UploadFails_ReturnsTransientServiceUnavailable()
    {
        _storage.UploadAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(ErrorMessages.FileStorage.UploadFailed));

        var result = await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailStorageFailed, result.Error);
    }

    [Fact]
    public async Task Generate_DisposesThePdfStream()
    {
        var stream = new MemoryStream([1, 2, 3]);
        _storage.OpenReadAsync(PaperKey, Arg.Any<CancellationToken>())
            .Returns(Result<FileStreamOutput>.Success(new FileStreamOutput(stream, "application/pdf", 3)));

        await _sut.GenerateAsync(PaperKey, force: false, CancellationToken.None);

        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task Backfill_GeneratesOnlyMissingPdfThumbnails()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix,
            folder + "Has Thumb.pdf", folder + "Missing A.pdf", folder + "Missing B.PDF", folder + "Book.docx");
        ReturnsListing("thumbnails/exam_papers/", PastPaperThumbnailRules.KeyFor(folder + "Has Thumb.pdf"));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.Generated);
        Assert.Equal(1, result.Value.Skipped);
        Assert.Equal(0, result.Value.Failed);
        Assert.False(result.Value.Cancelled);
        await _storage.Received(1).UploadAsync(PastPaperThumbnailRules.KeyFor(folder + "Missing A.pdf"),
            WebP, "image/webp", Arg.Any<CancellationToken>());
        await _storage.Received(1).UploadAsync(PastPaperThumbnailRules.KeyFor(folder + "Missing B.PDF"),
            WebP, "image/webp", Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().OpenReadAsync(folder + "Has Thumb.pdf", Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().OpenReadAsync(folder + "Book.docx", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_RenderFailure_CountsFailureAndContinues()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix, folder + "Corrupt.pdf", folder + "Good.pdf");
        ReturnsListing("thumbnails/exam_papers/");
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed),
                Result<byte[]>.Success(WebP));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.Equal(1, result.Value.Generated);
        Assert.Equal(1, result.Value.Failed);
        await _storage.Received(1).UploadAsync(PastPaperThumbnailRules.KeyFor(folder + "Good.pdf"),
            WebP, "image/webp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_Cancelled_StopsBeforeNextDocument()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix, folder + "A.pdf", folder + "B.pdf", folder + "C.pdf");
        ReturnsListing("thumbnails/exam_papers/");
        using var cts = new CancellationTokenSource();
        _renderer.RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cts.Cancel();
                return Result<byte[]>.Success(WebP);
            });

        var result = await _sut.BackfillMissingAsync(cts.Token);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Cancelled);
        Assert.Equal(1, result.Value.Generated);
        await _renderer.Received(1).RenderFirstPageAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_StorageThrowsOnCancellation_ReturnsCancelledCounts()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix, folder + "A.pdf", folder + "B.pdf");
        ReturnsListing("thumbnails/exam_papers/");
        using var cts = new CancellationTokenSource();
        _storage.OpenReadAsync(folder + "B.pdf", Arg.Any<CancellationToken>())
            .Returns<Result<FileStreamOutput>>(_ =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        var result = await _sut.BackfillMissingAsync(cts.Token);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Cancelled);
        Assert.Equal(1, result.Value.Generated);
    }

    [Fact]
    public async Task Backfill_SkipsPapersWithFailureMarker()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix, folder + "Bad.pdf", folder + "Good.pdf");
        ReturnsListing("thumbnails/exam_papers/", PastPaperThumbnailRules.FailureMarkerKeyFor(folder + "Bad.pdf"));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.Equal(1, result.Value.Generated);
        Assert.Equal(1, result.Value.Skipped);
        await _storage.DidNotReceive().OpenReadAsync(folder + "Bad.pdf", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_SkipsOversizedAndInvalidKeysWithoutDownloading()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        _storage.ListAsync(PastPaperKeyParser.KeyPrefix, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Success(new List<StoredObjectInfo>
            {
                new(folder + "Huge.pdf", PastPaperUploadRules.MaxFileSizeBytes + 1, null),
                new("exam_papers/stray.pdf", 100, null),
                new(folder + "Fine.pdf", 100, null)
            }));
        ReturnsListing("thumbnails/exam_papers/");

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.Equal(1, result.Value.Generated);
        Assert.Equal(2, result.Value.Skipped);
        await _storage.Received(1).OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _storage.Received(1).OpenReadAsync(folder + "Fine.pdf", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_UnexpectedException_CountsFailureAndContinues()
    {
        const string folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
        ReturnsListing(PastPaperKeyParser.KeyPrefix, folder + "Explodes.pdf", folder + "Good.pdf");
        ReturnsListing("thumbnails/exam_papers/");
        _storage.OpenReadAsync(folder + "Explodes.pdf", Arg.Any<CancellationToken>())
            .Returns<Result<FileStreamOutput>>(_ => throw new InvalidOperationException("bug"));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.Generated);
        Assert.Equal(1, result.Value.Failed);
        await _storage.Received(1).UploadAsync(PastPaperThumbnailRules.KeyFor(folder + "Good.pdf"),
            WebP, "image/webp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_PaperListingFails_ReturnsServiceUnavailable()
    {
        _storage.ListAsync(PastPaperKeyParser.KeyPrefix, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Failure(
                ErrorMessages.FileStorage.ListFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Empty(_renderer.ReceivedCalls());
    }

    [Fact]
    public async Task Backfill_ThumbnailListingFails_DoesNotRegenerateEverything()
    {
        ReturnsListing(PastPaperKeyParser.KeyPrefix, PaperKey);
        _storage.ListAsync("thumbnails/exam_papers/", Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Failure(
                ErrorMessages.FileStorage.ListFailed, ErrorType.ServiceUnavailable));

        var result = await _sut.BackfillMissingAsync(CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Empty(_renderer.ReceivedCalls());
    }
}
