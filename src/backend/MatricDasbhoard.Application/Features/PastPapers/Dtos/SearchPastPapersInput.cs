namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A full-text search over past paper content.
/// </summary>
/// <param name="Query">The free-text query (web search syntax: quoted phrases, <c>or</c>, <c>-term</c>).</param>
/// <param name="Filter">Catalog metadata filters.</param>
/// <param name="PageNumber">One-based page number (of papers, not chunks).</param>
/// <param name="PageSize">Papers per page.</param>
public sealed record SearchPastPapersInput(string Query, PastPaperFilterInput Filter, int PageNumber, int PageSize);
