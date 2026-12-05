using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Models;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Search orchestration: fallback, catalog join, filtering, grouping, paging, and snippets.</summary>
public class PastPaperSearchServiceTests
{
    private readonly IPastPaperCatalogSource _catalog = Substitute.For<IPastPaperCatalogSource>();
    private readonly IPastPaperIndexRepository _repository = Substitute.For<IPastPaperIndexRepository>();
    private readonly PastPaperSearchService _sut;

    private static readonly PastPaperOutput Maths = Paper("a", "Mathematics", 2024);
    private static readonly PastPaperOutput Physics = Paper("b", "Physical Sciences", 2023);
    private static readonly PastPaperOutput Biology = Paper("c", "Life Sciences", 2024);

    public PastPaperSearchServiceTests()
    {
        _sut = new PastPaperSearchService(_catalog, _repository, NullLogger<PastPaperSearchService>.Instance);
        _catalog.GetCatalogAsync(Arg.Any<CancellationToken>()).Returns(new PastPaperCatalog(
            [Entry(Maths), Entry(Physics), Entry(Biology)]));
        _repository.GetSnippetsAsync(Arg.Any<string>(), Arg.Any<PastPaperTextQueryMode>(),
                Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Result<IReadOnlyDictionary<Guid, string>>.Success(
                call.Arg<IReadOnlyCollection<Guid>>().ToDictionary(id => id, id => $"snippet {id}")));
    }

    private static PastPaperOutput Paper(string idChar, string subject, int year) => new(
        new string(idChar[0], 32), subject + " P1", subject, year, PastPaperSession.November, 12, 1,
        PastPaperKind.QuestionPaper, PastPaperLanguage.English, null, "pdf", 1, null);

    private static PastPaperCatalogEntry Entry(PastPaperOutput paper) => new($"exam_papers/{paper.Id}.pdf", paper, null);

    private static PastPaperChunkMatch Match(PastPaperOutput paper, int page, double rank) =>
        new(Guid.NewGuid(), paper.Id, page, rank);

    private void Returns(PastPaperTextQueryMode mode, params PastPaperChunkMatch[] matches) =>
        _repository.SearchAsync(Arg.Any<string>(), mode, Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperChunkMatch>>.Success(matches));

    private static SearchPastPapersInput Input(string query = "kinetic energy", PastPaperFilterInput? filter = null,
        int page = 1, int size = 10) => new(query, filter ?? new PastPaperFilterInput(), page, size);

    [Fact]
    public async Task Search_GroupsByPaperInRankOrder_WithThreeDistinctPagesMax()
    {
        var best = Match(Physics, 4, 0.9);
        Returns(PastPaperTextQueryMode.AllTerms,
            best, Match(Maths, 1, 0.8), Match(Physics, 4, 0.7), Match(Physics, 5, 0.6), Match(Physics, 6, 0.5),
            Match(Physics, 7, 0.4));

        var result = await _sut.SearchAsync(Input(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2, result.Value.TotalCount);
        Assert.Equal([Physics.Id, Maths.Id], result.Value.Items.Select(i => i.Paper.Id));
        var physics = result.Value.Items[0];
        Assert.Equal([4, 5, 6], physics.Hits.Select(h => h.PageNumber));
        Assert.Equal(0.9, physics.Score);
        Assert.Equal($"snippet {best.ChunkId}", physics.Hits[0].Snippet);
        await _repository.DidNotReceive().SearchAsync(Arg.Any<string>(), PastPaperTextQueryMode.AnyTerm,
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_NoStrictHits_FallsBackToAnyTermAndHighlightsInThatMode()
    {
        Returns(PastPaperTextQueryMode.AllTerms);
        Returns(PastPaperTextQueryMode.AnyTerm, Match(Maths, 2, 0.3));

        var result = await _sut.SearchAsync(Input("what is kinetic energy"), CancellationToken.None);

        Assert.Equal(Maths.Id, Assert.Single(result.Value.Items).Paper.Id);
        await _repository.Received(1).GetSnippetsAsync("what is kinetic energy", PastPaperTextQueryMode.AnyTerm,
            null, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_SingleTermWithoutHits_DoesNotFallBack()
    {
        Returns(PastPaperTextQueryMode.AllTerms);

        var result = await _sut.SearchAsync(Input("photosynthesis"), CancellationToken.None);

        Assert.Empty(result.Value.Items);
        await _repository.DidNotReceive().SearchAsync(Arg.Any<string>(), PastPaperTextQueryMode.AnyTerm,
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_AppliesCatalogFiltersAndDropsPapersMissingFromCatalog()
    {
        var unknown = Paper("f", "Unknown", 2024);
        Returns(PastPaperTextQueryMode.AllTerms,
            Match(unknown, 1, 1.0), Match(Physics, 1, 0.9), Match(Maths, 1, 0.8), Match(Biology, 1, 0.7));

        var result = await _sut.SearchAsync(Input(filter: new PastPaperFilterInput(Year: 2024)), CancellationToken.None);

        Assert.Equal([Maths.Id, Biology.Id], result.Value.Items.Select(i => i.Paper.Id));
        Assert.Equal(2, result.Value.TotalCount);
        await _repository.Received(1).SearchAsync(Arg.Any<string>(), PastPaperTextQueryMode.AllTerms,
            Arg.Is<IReadOnlyCollection<string>?>(ids => ids != null && ids.Order().SequenceEqual(new[] { Maths.Id, Biology.Id }.Order())),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_WithoutFilters_DoesNotRestrictPapers()
    {
        Returns(PastPaperTextQueryMode.AllTerms, Match(Maths, 1, 0.8));

        await _sut.SearchAsync(Input(), CancellationToken.None);

        await _repository.Received(1).SearchAsync(Arg.Any<string>(), PastPaperTextQueryMode.AllTerms, null,
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_FilterMatchingNoCatalogPaper_ReturnsEmptyWithoutQuerying()
    {
        var result = await _sut.SearchAsync(Input(filter: new PastPaperFilterInput(Year: 2001)), CancellationToken.None);
        var sources = await _sut.RetrieveSourcesAsync("energy", new PastPaperFilterInput(Year: 2001), 8, CancellationToken.None);

        Assert.Empty(result.Value.Items);
        Assert.Equal(0, result.Value.TotalCount);
        Assert.Empty(sources.Value);
        await _repository.DidNotReceive().SearchAsync(Arg.Any<string>(), Arg.Any<PastPaperTextQueryMode>(),
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_StrictMatchesOnlyOutsideCatalog_StillFallsBack()
    {
        Returns(PastPaperTextQueryMode.AllTerms, Match(Paper("f", "Removed", 2024), 1, 0.9));
        Returns(PastPaperTextQueryMode.AnyTerm, Match(Maths, 2, 0.3));

        var result = await _sut.SearchAsync(Input("kinetic energy"), CancellationToken.None);

        Assert.Equal(Maths.Id, Assert.Single(result.Value.Items).Paper.Id);
    }

    [Fact]
    public async Task Search_PagesOverPapersAndOnlyFetchesSnippetsForThePage()
    {
        Returns(PastPaperTextQueryMode.AllTerms, Match(Physics, 1, 0.9), Match(Maths, 1, 0.8), Match(Biology, 1, 0.7));

        var result = await _sut.SearchAsync(Input(page: 2, size: 2), CancellationToken.None);

        Assert.Equal(3, result.Value.TotalCount);
        Assert.Equal(Biology.Id, Assert.Single(result.Value.Items).Paper.Id);
        await _repository.Received(1).GetSnippetsAsync(Arg.Any<string>(), Arg.Any<PastPaperTextQueryMode>(),
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_PageBeyondResults_ReturnsEmptyPage()
    {
        Returns(PastPaperTextQueryMode.AllTerms, Match(Maths, 1, 0.8));

        var result = await _sut.SearchAsync(Input(page: int.MaxValue), CancellationToken.None);

        Assert.Empty(result.Value.Items);
        Assert.Equal(1, result.Value.TotalCount);
    }

    [Fact]
    public async Task Search_CatalogUnavailable_ReturnsServiceUnavailable()
    {
        _catalog.GetCatalogAsync(Arg.Any<CancellationToken>()).Returns(PastPaperCatalog.Unavailable());

        var result = await _sut.SearchAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Search_IndexUnavailable_ReturnsServiceUnavailable()
    {
        _repository.SearchAsync(Arg.Any<string>(), Arg.Any<PastPaperTextQueryMode>(), Arg.Any<IReadOnlyCollection<string>?>(),
                Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperChunkMatch>>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable));

        var result = await _sut.SearchAsync(Input(), CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.SearchUnavailable, result.Error);
    }

    [Fact]
    public async Task Retrieve_ReturnsContentInRankOrderUpToLimit()
    {
        var first = Match(Physics, 3, 0.9);
        var second = Match(Maths, 2, 0.8);
        Returns(PastPaperTextQueryMode.AllTerms, first, second, Match(Biology, 1, 0.1));
        _repository.GetContentsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Result<IReadOnlyDictionary<Guid, string>>.Success(
                call.Arg<IReadOnlyCollection<Guid>>().ToDictionary(id => id, id => $"text {id}")));

        var result = await _sut.RetrieveSourcesAsync("energy", new PastPaperFilterInput(), 2, CancellationToken.None);

        Assert.Equal([(Physics.Id, 3), (Maths.Id, 2)], result.Value.Select(s => (s.Paper.Id, s.PageNumber)));
        Assert.Equal($"text {first.ChunkId}", result.Value[0].Content);
    }

    [Fact]
    public async Task SearchAndRetrieve_SendAtMostTwelveTermsToTheDatabase()
    {
        Returns(PastPaperTextQueryMode.AllTerms, Match(Maths, 1, 0.8));
        var longText = string.Join(' ', Enumerable.Range(1, 40).Select(i => $"term{i}"));
        var expected = string.Join(' ', Enumerable.Range(1, 12).Select(i => $"term{i}"));
        _repository.GetContentsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyDictionary<Guid, string>>.Success(new Dictionary<Guid, string>()));

        await _sut.SearchAsync(Input(longText), CancellationToken.None);
        await _sut.RetrieveSourcesAsync(longText, new PastPaperFilterInput(), 8, CancellationToken.None);

        await _repository.Received(2).SearchAsync(expected, PastPaperTextQueryMode.AllTerms,
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _repository.Received(1).GetSnippetsAsync(expected, Arg.Any<PastPaperTextQueryMode>(),
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().SearchAsync(longText, Arg.Any<PastPaperTextQueryMode>(),
            Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Retrieve_NoMatches_ReturnsEmptyWithoutReadingContent()
    {
        Returns(PastPaperTextQueryMode.AllTerms);
        Returns(PastPaperTextQueryMode.AnyTerm);

        var result = await _sut.RetrieveSourcesAsync("nothing here", new PastPaperFilterInput(), 8, CancellationToken.None);

        Assert.Empty(result.Value);
        await _repository.DidNotReceive().GetContentsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }
}
