using System.Net;
using System.Net.Http.Json;
using MatricDasbhoard.Api.Tests.Contracts;
using MatricDasbhoard.Api.Tests.Fixtures;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Api.Tests.Controllers;

/// <summary>Public past paper content search endpoint through the full HTTP pipeline (anonymous callers).</summary>
public class PastPaperSearchEndpointTests : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    private const string Url = "/api/v1/past-papers/search";
    private const string PaperId = "0123456789abcdef0123456789abcdef";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public PastPaperSearchEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        factory.ResetMocks();
        _client = factory.CreateClient();
    }

    public void Dispose() => _client.Dispose();

    private static PastPaperOutput Paper() => new(
        PaperId, "Physical Sciences P1 Nov 2024 Eng", "Physical Sciences", 2024, PastPaperSession.November, 12, 1,
        PastPaperKind.QuestionPaper, PastPaperLanguage.English, null, "pdf", 1024, null);

    private void ReturnsResults(int total = 1, int page = 1, int size = 10) =>
        _factory.PastPaperSearchService.SearchAsync(Arg.Any<SearchPastPapersInput>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperSearchOutput>.Success(new PastPaperSearchOutput(
                [new PastPaperSearchResultOutput(Paper(), [new PastPaperSearchHitOutput(3, "the <<kinetic>> energy")], 0.75)],
                total, page, size)));

    [Fact]
    public async Task Search_Anonymous_ReturnsFrozenShape()
    {
        ReturnsResults(total: 21);

        using var response = await _client.GetAsync($"{Url}?q=kinetic%20energy");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var contract = await response.Content.ReadFromJsonAsync<PastPaperSearchContract>();
        Assert.NotNull(contract);
        Assert.Equal(21, contract.TotalCount);
        Assert.Equal(10, contract.PageSize);
        Assert.Equal(3, contract.TotalPages);
        Assert.True(contract.HasNextPage);
        var item = Assert.Single(contract.Items);
        Assert.Equal(new PastPaperContract(PaperId, "Physical Sciences P1 Nov 2024 Eng", "Physical Sciences", 2024,
            "November", 12, 1, "QuestionPaper", "English", null, "pdf", 1024, null), item.Paper);
        Assert.Equal(0.75, item.Score);
        Assert.Equal(new PastPaperSearchHitContract(3, "the <<kinetic>> energy"), Assert.Single(item.Hits));
    }

    [Fact]
    public async Task Search_BindsQueryFiltersAndDefaults()
    {
        ReturnsResults();

        using var response = await _client.GetAsync(
            $"{Url}?q=%20vectors%20&subject=Mathematics&year=2023&session=MayJune&grade=12&language=Afrikaans" +
            "&paperNumber=2&kind=Memo&pageNumber=3&pageSize=50");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _factory.PastPaperSearchService.Received(1).SearchAsync(
            new SearchPastPapersInput(" vectors ", new PastPaperFilterInput("Mathematics", 2023,
                PastPaperSession.MayJune, 12, PastPaperLanguage.Afrikaans, 2, PastPaperKind.Memo), 3, 50),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=a")]
    [InlineData("?q=%20%20a%20")]
    [InlineData("?q=ok&pageSize=51")]
    [InlineData("?q=ok&pageNumber=0")]
    [InlineData("?q=ok&grade=9")]
    [InlineData("?q=ok&year=1999")]
    public async Task Search_InvalidQuery_ReturnsValidationProblem(string query)
    {
        using var response = await _client.GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await _factory.PastPaperSearchService.DidNotReceive()
            .SearchAsync(Arg.Any<SearchPastPapersInput>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_QueryTooLong_ReturnsValidationProblem()
    {
        using var response = await _client.GetAsync($"{Url}?q={new string('a', 201)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_IndexUnavailable_Returns503ProblemDetails()
    {
        _factory.PastPaperSearchService.SearchAsync(Arg.Any<SearchPastPapersInput>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperSearchOutput>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable));

        using var response = await _client.GetAsync($"{Url}?q=energy");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
