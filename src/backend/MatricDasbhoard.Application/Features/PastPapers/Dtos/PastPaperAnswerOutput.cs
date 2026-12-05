namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A generated answer grounded in past paper content.
/// </summary>
/// <param name="Answer">The answer text, citing sources as <c>[n]</c>.</param>
/// <param name="Citations">The sources the answer cites, by index.</param>
public sealed record PastPaperAnswerOutput(string Answer, IReadOnlyList<PastPaperCitationOutput> Citations);

/// <summary>
/// A source cited in an answer.
/// </summary>
/// <param name="Index">The <c>n</c> used in the answer's <c>[n]</c> markers.</param>
/// <param name="Paper">The cited paper.</param>
/// <param name="PageNumber">The one-based page of the cited text.</param>
public sealed record PastPaperCitationOutput(int Index, PastPaperOutput Paper, int PageNumber);
