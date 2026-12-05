namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A page of papers whose content matches a search, best match first.
/// </summary>
/// <param name="Items">The matching papers on this page.</param>
/// <param name="TotalCount">The number of matching papers among the best-ranked candidates.</param>
/// <param name="PageNumber">The one-based page number.</param>
/// <param name="PageSize">Papers per page.</param>
public sealed record PastPaperSearchOutput(
    IReadOnlyList<PastPaperSearchResultOutput> Items, int TotalCount, int PageNumber, int PageSize);

/// <summary>
/// One paper matching a content search.
/// </summary>
/// <param name="Paper">The paper's catalog metadata.</param>
/// <param name="Hits">Up to three best-matching pages, best first.</param>
/// <param name="Score">The rank of the paper's best match (higher is better; only comparable within one search).</param>
public sealed record PastPaperSearchResultOutput(
    PastPaperOutput Paper, IReadOnlyList<PastPaperSearchHitOutput> Hits, double Score);

/// <summary>
/// A matching page within a paper.
/// </summary>
/// <param name="PageNumber">The one-based page number.</param>
/// <param name="Snippet">
/// Plain text around the match with matched words wrapped in <c>&lt;&lt;</c> and <c>&gt;&gt;</c>. Never HTML.
/// </param>
public sealed record PastPaperSearchHitOutput(int PageNumber, string Snippet);
