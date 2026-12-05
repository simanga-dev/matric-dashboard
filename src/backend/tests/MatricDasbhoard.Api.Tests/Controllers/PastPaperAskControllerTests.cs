using System.Net;
using System.Net.Http.Json;
using MatricDasbhoard.Api.Tests.Contracts;
using MatricDasbhoard.Api.Tests.Fixtures;
using MatricDasbhoard.Application.Features.Authentication.Dtos;
using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Identity.Constants;
using MatricDasbhoard.Shared;
using Microsoft.AspNetCore.Mvc;

namespace MatricDasbhoard.Api.Tests.Controllers;

/// <summary>
/// Past paper question answering through the full HTTP pipeline with the real ask service over substituted
/// search and chat completion services.
/// </summary>
public class PastPaperAskControllerTests : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    private const string Url = "/api/v1/past-papers/ask";
    private const string PaperId = "0123456789abcdef0123456789abcdef";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public PastPaperAskControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        factory.ResetMocks();
        _client = factory.CreateClient();
    }

    public void Dispose() => _client.Dispose();

    private void CurrentUser(bool confirmed) =>
        _factory.UserService.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Result<UserOutput>.Success(
            new UserOutput(Guid.Parse(TestAuthHandler.DefaultUserId), "test@example.com", null, null, null, null,
                false, ["User"], [AppPermissions.PastPapers.Ask], IsEmailConfirmed: confirmed)));

    private static PastPaperOutput Paper() => new(
        PaperId, "Physical Sciences P1 Nov 2024 Eng", "Physical Sciences", 2024, PastPaperSession.November, 12, 1,
        PastPaperKind.QuestionPaper, PastPaperLanguage.English, null, "pdf", 1024, null);

    private static readonly string AskUser = TestAuth.WithPermissions(AppPermissions.PastPapers.Ask);

    private async Task<HttpResponseMessage> PostAsync(object body, string? authorization = null, bool anonymous = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(body) };
        if (!anonymous)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization ?? AskUser);
        }

        return await _client.SendAsync(request);
    }

    private void ConfiguredWithSources()
    {
        CurrentUser(confirmed: true);
        _factory.ChatCompletionService.IsConfigured.Returns(true);
        _factory.PastPaperSearchService.RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(),
                Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperSourceChunk>>.Success(
                [new PastPaperSourceChunk(Paper(), 6, "Kinetic energy is the energy of motion.")]));
    }

    [Fact]
    public async Task Ask_Anonymous_Returns401()
    {
        using var response = await PostAsync(new { question = "What is kinetic energy?" }, anonymous: true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await _factory.ChatCompletionService.DidNotReceive()
            .CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_WithoutAskPermission_Returns403()
    {
        ConfiguredWithSources();

        using var response = await PostAsync(new { question = "What is kinetic energy?" }, authorization: TestAuth.User());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await _factory.PastPaperSearchService.DidNotReceive().RetrieveSourcesAsync(Arg.Any<string>(),
            Arg.Any<PastPaperFilterInput>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_UnconfirmedEmail_Returns403ProblemDetails()
    {
        ConfiguredWithSources();
        CurrentUser(confirmed: false);

        using var response = await PostAsync(new { question = "What is kinetic energy?" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(ErrorMessages.PastPapers.AskEmailNotConfirmed, problem?.Detail);
        await _factory.ChatCompletionService.DidNotReceive()
            .CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_Superuser_IsAllowed()
    {
        ConfiguredWithSources();
        _factory.ChatCompletionService.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Success("Answer [1]."));

        using var response = await PostAsync(new { question = "What is kinetic energy?" }, authorization: TestAuth.Superuser());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ask_Unconfigured_Returns503ProblemDetails()
    {
        _factory.ChatCompletionService.IsConfigured.Returns(false);

        using var response = await PostAsync(new { question = "What is kinetic energy?" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(ErrorMessages.PastPapers.AskNotConfigured, problem?.Detail);
    }

    [Fact]
    public async Task Ask_Authenticated_ReturnsFrozenAnswerShapeAndBindsFilters()
    {
        ConfiguredWithSources();
        _factory.ChatCompletionService.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Success("It is the energy of motion [1]."));

        using var response = await PostAsync(new
        {
            question = "What is kinetic energy?",
            subject = "Physical Sciences",
            year = 2024,
            session = "November",
            kind = "QuestionPaper"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var contract = await response.Content.ReadFromJsonAsync<AskPastPapersContract>();
        Assert.NotNull(contract);
        Assert.Equal("It is the energy of motion [1].", contract.Answer);
        var citation = Assert.Single(contract.Citations);
        Assert.Equal(1, citation.Index);
        Assert.Equal(6, citation.PageNumber);
        Assert.Equal(new PastPaperContract(PaperId, "Physical Sciences P1 Nov 2024 Eng", "Physical Sciences", 2024,
            "November", 12, 1, "QuestionPaper", "English", null, "pdf", 1024, null), citation.Paper);
        await _factory.PastPaperSearchService.Received(1).RetrieveSourcesAsync("What is kinetic energy?",
            new PastPaperFilterInput("Physical Sciences", 2024, PastPaperSession.November, Kind: PastPaperKind.QuestionPaper),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_ModelUnavailable_Returns503()
    {
        ConfiguredWithSources();
        _factory.ChatCompletionService.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Failure(ErrorMessages.PastPapers.AskUnavailable, ErrorType.ServiceUnavailable));

        using var response = await PostAsync(new { question = "What is kinetic energy?" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("   ab   ")]
    public async Task Ask_InvalidQuestion_Returns400(string question)
    {
        _factory.ChatCompletionService.IsConfigured.Returns(true);

        using var response = await PostAsync(new { question });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Ask_QuestionTooLong_Returns400()
    {
        using var response = await PostAsync(new { question = new string('a', 501) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ask_InvalidFilter_Returns400()
    {
        using var response = await PostAsync(new { question = "What is kinetic energy?", grade = 9 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
