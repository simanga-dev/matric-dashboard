using JetBrains.Annotations;
using MatricDasbhoard.WebApi.Shared;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.SearchPastPapers;

/// <summary>
/// Paginated papers whose content matches a search, best match first.
/// </summary>
[UsedImplicitly]
public class SearchPastPapersResponse : PaginatedResponse
{
    /// <summary>The matching papers for the current page.</summary>
    public IReadOnlyList<PastPaperSearchResultResponse> Items { get; init; } = [];
}

/// <summary>
/// One paper matching a content search.
/// </summary>
[UsedImplicitly]
public class PastPaperSearchResultResponse
{
    /// <summary>The paper, in the same shape as the list endpoint.</summary>
    public PastPaperResponse Paper { get; init; } = new();

    /// <summary>Up to three best-matching pages of the paper, best first.</summary>
    public IReadOnlyList<PastPaperSearchHitResponse> Hits { get; init; } = [];

    /// <summary>The relevance of the paper's best match. Higher is better; only comparable within one search.</summary>
    public double Score { get; init; }
}

/// <summary>
/// A matching page within a paper.
/// </summary>
[UsedImplicitly]
public class PastPaperSearchHitResponse
{
    /// <summary>The one-based page number.</summary>
    public int PageNumber { get; init; }

    /// <summary>
    /// Plain text around the match. Matched words are wrapped in "&lt;&lt;" and "&gt;&gt;" markers, which never occur
    /// in the source text. Render as text, never as HTML.
    /// </summary>
    public string Snippet { get; init; } = string.Empty;
}
