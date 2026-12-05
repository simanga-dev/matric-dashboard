using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Search;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Models;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Searches indexed past paper text and joins the matches with the cached catalog.
/// <para>
/// Papers are not in the database, so catalog filters are resolved in memory to the set of allowed paper ids,
/// which the repository applies in SQL before its <see cref="CandidateLimit"/> cap (an empty set returns no
/// results without querying). Matches for papers that have since left the catalog are dropped in memory, the
/// rest are grouped by paper in rank order, and snippets are computed only for the hits on the requested page.
/// Very broad queries count papers among the best candidates rather than across every matching chunk.
/// Queries and questions are cut to <see cref="PastPaperSearchQuery.MaxTerms"/> terms before they reach the
/// database.
/// </para>
/// </summary>
internal sealed class PastPaperSearchService(
    IPastPaperCatalogSource catalogSource,
    IPastPaperIndexRepository repository,
    ILogger<PastPaperSearchService> logger) : IPastPaperSearchService
{
    /// <summary>The most chunk matches considered per query.</summary>
    internal const int CandidateLimit = 500;

    /// <summary>The most page hits returned per paper.</summary>
    internal const int MaxHitsPerPaper = 3;

    /// <inheritdoc />
    public async Task<Result<PastPaperSearchOutput>> SearchAsync(
        SearchPastPapersInput input, CancellationToken cancellationToken)
    {
        var catalog = await catalogSource.GetCatalogAsync(cancellationToken);
        if (!catalog.IsAvailable)
        {
            return Result<PastPaperSearchOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        var query = PastPaperSearchQuery.LimitTerms(input.Query);
        var paperIds = AllowedPaperIds(catalog, input.Filter);
        if (paperIds is { Count: 0 })
        {
            return Result<PastPaperSearchOutput>.Success(
                new PastPaperSearchOutput([], 0, input.PageNumber, input.PageSize));
        }

        var found = await FindAsync(query, paperIds, catalog, cancellationToken);
        if (!found.IsSuccess)
        {
            return Result<PastPaperSearchOutput>.Failure(
                found.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        var (matches, mode) = found.Value;
        var groups = Group(matches, catalog, input.Filter);

        // Computed in long so a huge page number cannot overflow into an earlier page.
        var offset = ((long)input.PageNumber - 1) * input.PageSize;
        var page = offset >= groups.Count ? [] : groups.Skip((int)offset).Take(input.PageSize).ToList();

        var chunkIds = page.SelectMany(g => g.Hits).Select(h => h.ChunkId).ToList();
        var snippets = await repository.GetSnippetsAsync(query, mode, paperIds, chunkIds, cancellationToken);
        if (!snippets.IsSuccess)
        {
            return Result<PastPaperSearchOutput>.Failure(
                snippets.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        var items = page
            .Select(g => new PastPaperSearchResultOutput(
                g.Paper,
                g.Hits.Select(h => new PastPaperSearchHitOutput(
                    h.PageNumber, snippets.Value.GetValueOrDefault(h.ChunkId, string.Empty))).ToList(),
                g.Hits[0].Rank))
            .ToList();

        return Result<PastPaperSearchOutput>.Success(
            new PastPaperSearchOutput(items, groups.Count, input.PageNumber, input.PageSize));
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<PastPaperSourceChunk>>> RetrieveSourcesAsync(
        string query, PastPaperFilterInput filter, int maxChunks, CancellationToken cancellationToken)
    {
        var catalog = await catalogSource.GetCatalogAsync(cancellationToken);
        if (!catalog.IsAvailable)
        {
            return Result<IReadOnlyList<PastPaperSourceChunk>>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable);
        }

        var paperIds = AllowedPaperIds(catalog, filter);
        if (paperIds is { Count: 0 })
        {
            return Result<IReadOnlyList<PastPaperSourceChunk>>.Success([]);
        }

        var found = await FindAsync(PastPaperSearchQuery.LimitTerms(query), paperIds, catalog, cancellationToken);
        if (!found.IsSuccess)
        {
            return Result<IReadOnlyList<PastPaperSourceChunk>>.Failure(
                found.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        // Keep rank order across papers: take each group's hits, then sort the union by rank.
        var selected = Group(found.Value.Matches, catalog, filter)
            .SelectMany(g => g.Hits.Select(h => (g.Paper, Hit: h)))
            .OrderByDescending(x => x.Hit.Rank)
            .Take(Math.Max(0, maxChunks))
            .ToList();
        if (selected.Count == 0)
        {
            return Result<IReadOnlyList<PastPaperSourceChunk>>.Success([]);
        }

        var contents = await repository.GetContentsAsync(selected.Select(x => x.Hit.ChunkId).ToList(), cancellationToken);
        if (!contents.IsSuccess)
        {
            return Result<IReadOnlyList<PastPaperSourceChunk>>.Failure(
                contents.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        return Result<IReadOnlyList<PastPaperSourceChunk>>.Success(selected
            .Where(x => contents.Value.ContainsKey(x.Hit.ChunkId))
            .Select(x => new PastPaperSourceChunk(x.Paper, x.Hit.PageNumber, contents.Value[x.Hit.ChunkId]))
            .ToList());
    }

    /// <summary>
    /// Returns the ids of the catalog papers that pass <paramref name="filter"/>, or <c>null</c> when no filter
    /// is set (every paper allowed).
    /// </summary>
    private static List<string>? AllowedPaperIds(PastPaperCatalog catalog, PastPaperFilterInput filter) =>
        filter.IsEmpty
            ? null
            : catalog.Entries.Where(e => filter.Matches(e.Paper)).Select(e => e.Paper.Id).ToList();

    /// <summary>
    /// Runs the query with all terms required and, when that finds nothing usable (no match in an allowed,
    /// still-catalogued paper), with any term.
    /// </summary>
    private async Task<Result<(IReadOnlyList<PastPaperChunkMatch> Matches, PastPaperTextQueryMode Mode)>> FindAsync(
        string query, IReadOnlyCollection<string>? paperIds, PastPaperCatalog catalog, CancellationToken cancellationToken)
    {
        var strict = await repository.SearchAsync(
            query, PastPaperTextQueryMode.AllTerms, paperIds, CandidateLimit, cancellationToken);
        if (!strict.IsSuccess)
        {
            return Result<(IReadOnlyList<PastPaperChunkMatch>, PastPaperTextQueryMode)>.Failure(
                strict.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }

        var usable = strict.Value.Count(m => catalog.Find(m.PaperId) is not null);
        if (!PastPaperSearchQuery.ShouldFallback(usable, query))
        {
            return Result<(IReadOnlyList<PastPaperChunkMatch>, PastPaperTextQueryMode)>.Success(
                (strict.Value, PastPaperTextQueryMode.AllTerms));
        }

        logger.LogDebug("Past paper search found no chunk with every term; retrying with any term");
        var any = await repository.SearchAsync(
            query, PastPaperTextQueryMode.AnyTerm, paperIds, CandidateLimit, cancellationToken);
        return any.IsSuccess
            ? Result<(IReadOnlyList<PastPaperChunkMatch>, PastPaperTextQueryMode)>.Success(
                (any.Value, PastPaperTextQueryMode.AnyTerm))
            : Result<(IReadOnlyList<PastPaperChunkMatch>, PastPaperTextQueryMode)>.Failure(
                any.Error ?? ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
    }

    /// <summary>
    /// Groups rank-ordered matches by paper (best paper first), dropping papers missing from the catalog or
    /// failing the filters, and keeping the best match per page and at most <see cref="MaxHitsPerPaper"/> pages
    /// per paper.
    /// </summary>
    private static List<PaperGroup> Group(
        IReadOnlyList<PastPaperChunkMatch> matches, PastPaperCatalog catalog, PastPaperFilterInput filter)
    {
        var groups = new List<PaperGroup>();
        var byPaper = new Dictionary<string, PaperGroup>(StringComparer.Ordinal);
        var rejected = new HashSet<string>(StringComparer.Ordinal);

        foreach (var match in matches.OrderByDescending(m => m.Rank))
        {
            if (rejected.Contains(match.PaperId))
            {
                continue;
            }

            if (!byPaper.TryGetValue(match.PaperId, out var group))
            {
                var paper = catalog.Find(match.PaperId)?.Paper;
                if (paper is null || !filter.Matches(paper))
                {
                    rejected.Add(match.PaperId);
                    continue;
                }

                group = new PaperGroup(paper, []);
                byPaper.Add(match.PaperId, group);
                groups.Add(group);
            }

            if (group.Hits.Count < MaxHitsPerPaper && group.Hits.All(h => h.PageNumber != match.PageNumber))
            {
                group.Hits.Add(match);
            }
        }

        return groups;
    }

    /// <summary>A paper with its best matches, best first.</summary>
    private sealed record PaperGroup(PastPaperOutput Paper, List<PastPaperChunkMatch> Hits);
}
