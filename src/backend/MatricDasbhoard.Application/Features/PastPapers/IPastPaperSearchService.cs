using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Full-text search over indexed past paper content, joined with the public catalog.
/// </summary>
public interface IPastPaperSearchService
{
    /// <summary>
    /// Finds papers whose text matches <see cref="SearchPastPapersInput.Query"/>, grouped by paper with up to
    /// three highlighted page hits each. Runs the query with all terms required first and falls back to any
    /// term (see <see cref="Search.PastPaperSearchQuery.ShouldFallback"/>), after cutting the query to
    /// <see cref="Search.PastPaperSearchQuery.MaxTerms"/> terms. Papers that are no longer in the
    /// catalog or fail the filters are dropped.
    /// </summary>
    /// <param name="input">The query, filters, and paging.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The requested page, or a <c>ServiceUnavailable</c> failure when the catalog or the index cannot be read.
    /// </returns>
    Task<Result<PastPaperSearchOutput>> SearchAsync(SearchPastPapersInput input, CancellationToken cancellationToken);
}
