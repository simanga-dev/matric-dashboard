using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Answers questions from past paper content (retrieval-augmented generation).
/// </summary>
public interface IPastPaperAskService
{
    /// <summary>
    /// Retrieves the best-matching past paper text for the question and asks the language model to answer from
    /// it alone, citing sources. When nothing relevant is indexed, returns a fixed answer without calling the
    /// model.
    /// </summary>
    /// <param name="input">The question and filters.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The answer with the cited sources; a <c>Forbidden</c> failure when the caller's email address is not
    /// confirmed; or a <c>ServiceUnavailable</c> failure when the language model is not configured or unavailable,
    /// or the catalog or index cannot be read.
    /// </returns>
    Task<Result<PastPaperAnswerOutput>> AskAsync(AskPastPapersInput input, CancellationToken cancellationToken);
}
