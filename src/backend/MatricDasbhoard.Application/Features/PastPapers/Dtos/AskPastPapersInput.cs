namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A question to answer from past paper content.
/// </summary>
/// <param name="Question">The user's question (untrusted).</param>
/// <param name="Filter">Catalog metadata filters limiting which papers are used as sources.</param>
public sealed record AskPastPapersInput(string Question, PastPaperFilterInput Filter);
