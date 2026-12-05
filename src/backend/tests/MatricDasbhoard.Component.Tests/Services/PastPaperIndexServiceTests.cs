using MatricDasbhoard.Application.Features.FileStorage;
using MatricDasbhoard.Application.Features.FileStorage.Dtos;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Component.Tests.Fixtures;
using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Domain.Enums;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Persistence;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Infrastructure.Persistence;
using MatricDasbhoard.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>
/// Text indexing with a substituted extractor and storage, and the real repository on the in-memory provider
/// (state and chunk persistence only; full-text SQL is covered by <see cref="PastPaperIndexRepositoryPostgresTests"/>).
/// </summary>
public sealed class PastPaperIndexServiceTests : IDisposable
{
    private const string Folder = "exam_papers/2025 November NSC Examination Papers/Mathematics/";
    private const string PaperKey = Folder + "Maths P1 Nov 2025.pdf";
    private static readonly DateTimeOffset Modified = new(2025, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    private static readonly string LongPage = string.Concat(Enumerable.Repeat(
        "Determine the derivative of f at the given point and sketch the graph clearly. ", 40));

    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly IPdfTextExtractor _extractor = Substitute.For<IPdfTextExtractor>();
    private readonly MatricDasbhoardDbContext _db = TestDbContextFactory.Create();
    private readonly PastPaperIndexService _sut;

    public PastPaperIndexServiceTests()
    {
        var repository = new PastPaperIndexRepository(_db,
            NullLogger<BaseEntityRepository<PastPaperIndexState>>.Instance, NullLogger<PastPaperIndexRepository>.Instance);
        _sut = new PastPaperIndexService(_storage, _extractor, repository, new FakeTimeProvider(Now),
            NullLogger<PastPaperIndexService>.Instance);

        _storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result<FileStreamOutput>.Success(
                new FileStreamOutput(new MemoryStream([1, 2, 3]), "application/pdf", 3)));
        ExtractorReturns(new PdfPageText(1, "KEEP THIS PAGE BLANK"), new PdfPageText(2, LongPage),
            new PdfPageText(3, "Question 2: Prove that the sum of interior angles of a triangle is 180 degrees."));
        StorageLists(Stored(PaperKey));
    }

    public void Dispose() => _db.Dispose();

    private static StoredObjectInfo Stored(string key, DateTimeOffset? modified = null, long size = 1024) =>
        new(key, size, modified ?? Modified);

    private void StorageLists(params StoredObjectInfo[] objects) =>
        _storage.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Result<IReadOnlyList<StoredObjectInfo>>.Success(
                objects.Where(o => o.Key.StartsWith(call.Arg<string>(), StringComparison.Ordinal)).ToList()));

    private void ExtractorReturns(params PdfPageText[] pages) =>
        _extractor.ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PdfPageText>>.Success(pages));

    private void ExtractorFails(ErrorType errorType) =>
        _extractor.ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PdfPageText>>.Failure(ErrorMessages.PastPapers.TextExtractionFailed, errorType));

    private Task<PastPaperIndexState?> StateAsync(string key = PaperKey) =>
        _db.PastPaperIndexStates.AsNoTracking().SingleOrDefaultAsync(s => s.PaperId == PastPaperId.FromKey(key));

    [Fact]
    public async Task Index_NewPdf_StoresChunksWithPagesAndState()
    {
        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(PastPaperIndexOutcome.Indexed, result.Value);
        var chunks = await _db.PastPaperChunks.AsNoTracking().OrderBy(c => c.ChunkIndex).ToListAsync();
        Assert.True(chunks.Count >= 3);
        Assert.DoesNotContain(chunks, c => c.PageNumber == 1);
        Assert.Equal(3, chunks[^1].PageNumber);
        Assert.All(chunks, c => Assert.Equal(PastPaperId.FromKey(PaperKey), c.PaperId));

        var state = await StateAsync();
        Assert.NotNull(state);
        Assert.Equal(PastPaperIndexStatus.Indexed, state.Status);
        Assert.Equal(3, state.PageCount);
        Assert.Equal(chunks.Count, state.ChunkCount);
        Assert.Equal(Modified.UtcDateTime, state.SourceLastModified);
        Assert.Equal(Now.UtcDateTime, state.IndexedAt);
    }

    [Fact]
    public async Task Index_Current_SkipsExtraction()
    {
        await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        _extractor.ClearReceivedCalls();

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(PastPaperIndexOutcome.AlreadyIndexed, result.Value);
        await _extractor.DidNotReceive().ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Index_ObjectChanged_ReplacesChunks()
    {
        await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        StorageLists(Stored(PaperKey, Modified.AddDays(3)));
        ExtractorReturns(new PdfPageText(1, "Replacement page with completely different and sufficiently long content."));

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(PastPaperIndexOutcome.Indexed, result.Value);
        var chunk = Assert.Single(await _db.PastPaperChunks.AsNoTracking().ToListAsync());
        Assert.StartsWith("Replacement page", chunk.Content, StringComparison.Ordinal);
        Assert.Equal(Modified.AddDays(3).UtcDateTime, (await StateAsync())?.SourceLastModified);
    }

    [Fact]
    public async Task Index_PermanentFailure_IsRecordedAndNotRetriedUnlessForced()
    {
        ExtractorFails(ErrorType.Validation);

        var first = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        var second = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        var forced = await _sut.IndexAsync(PaperKey, force: true, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, first.ErrorType);
        Assert.Equal(PastPaperIndexOutcome.PreviouslyFailed, second.Value);
        Assert.Equal(ErrorType.Validation, forced.ErrorType);
        await _extractor.Received(2).ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
        Assert.Equal(PastPaperIndexStatus.Failed, (await StateAsync())?.Status);
        Assert.Empty(await _db.PastPaperChunks.ToListAsync());
    }

    [Fact]
    public async Task Index_TransientFailure_RecordsOnlyAPendingAttempt()
    {
        ExtractorFails(ErrorType.ServiceUnavailable);

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        var retried = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorType.ServiceUnavailable, retried.ErrorType);
        var state = await StateAsync();
        Assert.NotNull(state);
        Assert.Equal(PastPaperIndexStatus.Pending, state.Status);
        Assert.Equal(Now.UtcDateTime, state.IndexedAt);
        await _extractor.Received(2).ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Index_TransientFailureOnIndexedPaper_KeepsChunks()
    {
        await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        StorageLists(Stored(PaperKey, Modified.AddDays(1)));
        ExtractorFails(ErrorType.ServiceUnavailable);

        await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(PastPaperIndexStatus.Indexed, (await StateAsync())?.Status);
        Assert.NotEmpty(await _db.PastPaperChunks.ToListAsync());
    }

    [Fact]
    public async Task Backfill_PaperFailingTransiently_DoesNotStarveOthers()
    {
        var first = Folder + "A Paper Nov 2025.pdf";
        var second = Folder + "B Paper Nov 2025.pdf";
        StorageLists(Stored(first), Stored(second));
        _storage.OpenReadAsync(first, Arg.Any<CancellationToken>())
            .Returns(Result<FileStreamOutput>.Failure("storage down", ErrorType.ServiceUnavailable));

        var run1 = await _sut.BackfillAsync(batchSize: 1, CancellationToken.None);
        var run2 = await _sut.BackfillAsync(batchSize: 1, CancellationToken.None);

        Assert.Equal(1, run1.Value.Failed);
        Assert.Equal(1, run2.Value.Indexed);
        Assert.Equal(PastPaperIndexStatus.Indexed, (await StateAsync(second))?.Status);
        Assert.Equal(PastPaperIndexStatus.Pending, (await StateAsync(first))?.Status);
    }

    [Fact]
    public async Task Index_Oversized_RecordsFailureWithoutDownloading()
    {
        StorageLists(Stored(PaperKey, size: PastPaperUploadRules.MaxFileSizeBytes + 1));

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        await _storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(PastPaperIndexStatus.Failed, (await StateAsync())?.Status);
    }

    [Fact]
    public async Task Index_MissingObject_ReturnsNotFound()
    {
        StorageLists();

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.ErrorType);
    }

    [Fact]
    public async Task Index_NotPdf_IsSkipped()
    {
        var result = await _sut.IndexAsync(Folder + "Answer Book.docx", force: false, CancellationToken.None);

        Assert.Equal(PastPaperIndexOutcome.NotPdf, result.Value);
        await _storage.DidNotReceive().ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("thumbnails/" + PaperKey)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/../Mathematics/x.pdf")]
    public async Task Index_InvalidKey_IsRejected(string key)
    {
        var result = await _sut.IndexAsync(key, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
    }

    [Fact]
    public async Task Index_StorageListingFails_IsTransient()
    {
        _storage.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Failure("down", ErrorType.ServiceUnavailable));

        var result = await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Backfill_IndexesMissingInBatches_SkipsCurrentAndRemovesStale()
    {
        var keys = Enumerable.Range(1, 5).Select(i => $"{Folder}Maths P{i} Nov 2025.pdf").ToArray();
        const string staleKey = Folder + "Removed Paper Nov 2025.pdf";
        StorageLists([.. keys.Select(k => Stored(k)), Stored(staleKey), Stored(Folder + "Answer Book.docx")]);
        await _sut.IndexAsync(keys[0], force: false, CancellationToken.None);
        await _sut.IndexAsync(staleKey, force: false, CancellationToken.None);
        StorageLists([.. keys.Select(k => Stored(k)), Stored(Folder + "Answer Book.docx")]);
        _extractor.ClearReceivedCalls();

        var first = await _sut.BackfillAsync(batchSize: 3, CancellationToken.None);
        var second = await _sut.BackfillAsync(batchSize: 3, CancellationToken.None);

        Assert.Equal(new PastPaperIndexBackfillOutput(3, 1, 0, 1, 1, false), first.Value);
        Assert.Equal(new PastPaperIndexBackfillOutput(1, 4, 0, 0, 0, false), second.Value);
        await _extractor.Received(4).ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
        Assert.Null(await StateAsync(staleKey));
        Assert.DoesNotContain(await _db.PastPaperChunks.Select(c => c.PaperId).ToListAsync(),
            id => id == PastPaperId.FromKey(staleKey));
    }

    [Fact]
    public async Task Backfill_FailedPaperIsSkippedUntilItChanges()
    {
        ExtractorFails(ErrorType.Validation);
        await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);
        _extractor.ClearReceivedCalls();

        var unchanged = await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);
        StorageLists(Stored(PaperKey, Modified.AddDays(1)));
        var changed = await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);

        Assert.Equal(1, unchanged.Value.Skipped);
        Assert.Equal(1, changed.Value.Failed);
        await _extractor.Received(1).ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_OnePaperThrows_RunContinues()
    {
        var other = Folder + "Maths P2 Nov 2025.pdf";
        StorageLists(Stored(PaperKey), Stored(other));
        _storage.OpenReadAsync(PaperKey, Arg.Any<CancellationToken>())
            .Returns<Result<FileStreamOutput>>(_ => throw new InvalidOperationException("bug"));

        var result = await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);

        Assert.Equal(1, result.Value.Indexed);
        Assert.Equal(1, result.Value.Failed);
        Assert.Equal(PastPaperIndexStatus.Indexed, (await StateAsync(other))?.Status);
    }

    [Fact]
    public async Task Backfill_EmptyListingWithIndexedPapers_KeepsTheIndex()
    {
        await _sut.IndexAsync(PaperKey, force: false, CancellationToken.None);
        StorageLists();

        var result = await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);

        Assert.Equal(0, result.Value.Removed);
        Assert.NotNull(await StateAsync());
        Assert.NotEmpty(await _db.PastPaperChunks.ToListAsync());
    }

    [Fact]
    public async Task Backfill_ListingFails_ReturnsServiceUnavailable()
    {
        _storage.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<StoredObjectInfo>>.Failure("down", ErrorType.ServiceUnavailable));

        var result = await _sut.BackfillAsync(batchSize: 10, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Backfill_CancelledMidRun_StopsAndReportsCancelled()
    {
        StorageLists(Stored(PaperKey), Stored(Folder + "Maths P2 Nov 2025.pdf"), Stored(Folder + "Maths P3 Nov 2025.pdf"));
        using var cts = new CancellationTokenSource();
        _extractor.ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cts.Cancel();
                return Result<IReadOnlyList<PdfPageText>>.Success([new PdfPageText(1, LongPage)]);
            });

        var result = await _sut.BackfillAsync(batchSize: 10, cts.Token);

        Assert.True(result.Value.Cancelled);
        Assert.Equal(2, result.Value.Remaining);
        await _extractor.Received(1).ExtractPagesAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }
}
