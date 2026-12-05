using MatricDasbhoard.Application.Features.Chat;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Search;
using MatricDasbhoard.Application.Identity;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Answers questions from past paper content: retrieves the best-matching chunks through
/// <see cref="IPastPaperSearchService"/>, builds a grounded prompt with <see cref="PastPaperPromptBuilder"/>, asks
/// <see cref="IChatCompletionService"/>, and maps the <c>[n]</c> markers in the reply back to papers and pages.
/// The model is not called when it is unconfigured, when the caller's email address is not confirmed (unconfirmed
/// accounts can sign in, so this stops throwaway sign-ups from spending money), or when no text matches.
/// </summary>
internal sealed class PastPaperAskService(
    IPastPaperSearchService searchService,
    IChatCompletionService chatCompletionService,
    IUserService userService,
    ILogger<PastPaperAskService> logger) : IPastPaperAskService
{
    /// <summary>The most chunks retrieved as sources for one question.</summary>
    internal const int MaxSources = 8;

    /// <inheritdoc />
    public async Task<Result<PastPaperAnswerOutput>> AskAsync(
        AskPastPapersInput input, CancellationToken cancellationToken)
    {
        if (!chatCompletionService.IsConfigured)
        {
            return Result<PastPaperAnswerOutput>.Failure(
                ErrorMessages.PastPapers.AskNotConfigured, ErrorType.ServiceUnavailable);
        }

        // Cached per user and invalidated when the account changes, so this is not a database read per call.
        var user = await userService.GetCurrentUserAsync(cancellationToken);
        if (!user.IsSuccess)
        {
            return Result<PastPaperAnswerOutput>.Failure(
                user.Error ?? ErrorMessages.Auth.NotAuthenticated, user.ErrorType ?? ErrorType.Unauthorized);
        }

        if (!user.Value.IsEmailConfirmed)
        {
            logger.LogInformation("Past paper question rejected: user '{UserId}' has not confirmed their email",
                user.Value.Id);
            return Result<PastPaperAnswerOutput>.Failure(
                ErrorMessages.PastPapers.AskEmailNotConfirmed, ErrorType.Forbidden);
        }

        var retrieved = await searchService.RetrieveSourcesAsync(
            input.Question, input.Filter, MaxSources, cancellationToken);
        if (!retrieved.IsSuccess)
        {
            return Result<PastPaperAnswerOutput>.Failure(
                retrieved.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        if (retrieved.Value.Count == 0)
        {
            logger.LogInformation("Past paper question answered without the model: no matching text");
            return Result<PastPaperAnswerOutput>.Success(
                new PastPaperAnswerOutput(PastPaperPromptBuilder.NoSourcesAnswer, []));
        }

        var prompt = PastPaperPromptBuilder.Build(input.Question, retrieved.Value);
        var completion = await chatCompletionService.CompleteAsync(prompt.Messages, cancellationToken);
        if (!completion.IsSuccess)
        {
            return Result<PastPaperAnswerOutput>.Failure(
                completion.Error ?? ErrorMessages.PastPapers.AskUnavailable, ErrorType.ServiceUnavailable);
        }

        var citations = PastPaperPromptBuilder.ExtractCitations(completion.Value, prompt.Sources.Count)
            .Select(index =>
            {
                var source = prompt.Sources[index - 1];
                return new PastPaperCitationOutput(index, source.Paper, source.PageNumber);
            })
            .ToList();

        logger.LogInformation("Past paper question answered from {Sources} sources with {Citations} citations",
            prompt.Sources.Count, citations.Count);
        return Result<PastPaperAnswerOutput>.Success(new PastPaperAnswerOutput(completion.Value, citations));
    }
}
