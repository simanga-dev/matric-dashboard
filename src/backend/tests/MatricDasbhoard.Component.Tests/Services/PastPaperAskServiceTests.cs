using MatricDasbhoard.Application.Features.Authentication.Dtos;
using MatricDasbhoard.Application.Features.Chat;
using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Search;
using MatricDasbhoard.Application.Identity;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Retrieval-augmented answering: gating, retrieval, prompt, and citation mapping.</summary>
public class PastPaperAskServiceTests
{
    private readonly IPastPaperSearchService _search = Substitute.For<IPastPaperSearchService>();
    private readonly IChatCompletionService _chat = Substitute.For<IChatCompletionService>();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly PastPaperAskService _sut;

    private static readonly PastPaperOutput Physics = new(
        new string('b', 32), "Physical Sciences P1", "Physical Sciences", 2024, PastPaperSession.November, 12, 1,
        PastPaperKind.Memo, PastPaperLanguage.English, null, "pdf", 1, null);

    private static readonly AskPastPapersInput Input =
        new("What is kinetic energy?", new PastPaperFilterInput(Subject: "Physical Sciences"));

    public PastPaperAskServiceTests()
    {
        _sut = new PastPaperAskService(_search, _chat, _users, NullLogger<PastPaperAskService>.Instance);
        _chat.IsConfigured.Returns(true);
        CurrentUser(confirmed: true);
        _search.RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperSourceChunk>>.Success(
            [
                new PastPaperSourceChunk(Physics, 4, "Kinetic energy is the energy an object has due to motion."),
                new PastPaperSourceChunk(Physics, 9, "Ek = 1/2 m v squared.")
            ]));
    }

    private void CurrentUser(bool confirmed) =>
        _users.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Result<UserOutput>.Success(new UserOutput(
            Guid.NewGuid(), "learner@example.com", null, null, null, null, false, [], [], IsEmailConfirmed: confirmed)));

    [Fact]
    public async Task Ask_UnconfirmedEmail_Returns403WithoutRetrievalOrModelCall()
    {
        CurrentUser(confirmed: false);

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskEmailNotConfirmed, result.Error);
        await _search.DidNotReceive().RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _chat.DidNotReceive().CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_UserLookupFails_PropagatesUnauthorized()
    {
        _users.GetCurrentUserAsync(Arg.Any<CancellationToken>())
            .Returns(Result<UserOutput>.Failure(ErrorMessages.Auth.NotAuthenticated, ErrorType.Unauthorized));

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(ErrorType.Unauthorized, result.ErrorType);
    }

    [Fact]
    public async Task Ask_Success_MapsCitationsToPapersAndPages()
    {
        _chat.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Success("It is the energy of motion [1], calculated as Ek = 1/2 mv^2 [2][7]."));

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.StartsWith("It is the energy of motion [1]", result.Value.Answer, StringComparison.Ordinal);
        Assert.Equal([new PastPaperCitationOutput(1, Physics, 4), new PastPaperCitationOutput(2, Physics, 9)],
            result.Value.Citations);
        await _search.Received(1).RetrieveSourcesAsync(Input.Question, Input.Filter, PastPaperAskService.MaxSources,
            Arg.Any<CancellationToken>());
        await _chat.Received(1).CompleteAsync(
            Arg.Is<IReadOnlyList<ChatMessage>>(m => m.Count == 2
                && m[0].Content == PastPaperPromptBuilder.SystemPrompt
                && m[1].Content.Contains("[2] Physical Sciences Paper 1 Memo 2024 November, page 9", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_Unconfigured_Returns503WithoutRetrievalOrModelCall()
    {
        _chat.IsConfigured.Returns(false);

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskNotConfigured, result.Error);
        await _search.DidNotReceive().RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_NoSources_ReturnsFixedAnswerWithoutCallingModel()
    {
        _search.RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperSourceChunk>>.Success([]));

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(PastPaperPromptBuilder.NoSourcesAnswer, result.Value.Answer);
        Assert.Empty(result.Value.Citations);
        await _chat.DidNotReceive().CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ask_ModelFails_Returns503()
    {
        _chat.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Failure(ErrorMessages.PastPapers.AskUnavailable, ErrorType.ServiceUnavailable));

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskUnavailable, result.Error);
    }

    [Fact]
    public async Task Ask_RetrievalFails_Returns503()
    {
        _search.RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperSourceChunk>>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable));

        var result = await _sut.AskAsync(Input, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        await _chat.DidNotReceive().CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>());
    }
}
