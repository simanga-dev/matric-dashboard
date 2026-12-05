using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Persistence;
using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.PastPapers;

/// <summary>
/// Persists the past paper text index: one <see cref="PastPaperIndexState"/> per paper plus its
/// <see cref="PastPaperChunk"/> rows, and runs full-text queries over the chunks.
/// </summary>
public interface IPastPaperIndexRepository : IBaseEntityRepository<PastPaperIndexState>
{
    /// <summary>
    /// Returns the index state of a paper.
    /// </summary>
    /// <param name="paperId">The paper identifier.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The state, or <c>null</c> when the paper was never indexed.</returns>
    Task<PastPaperIndexState?> FindStateAsync(string paperId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the index state of every paper (untracked).
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>All states, in no particular order.</returns>
    Task<IReadOnlyList<PastPaperIndexState>> GetStatesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the paper's chunks with <paramref name="chunks"/> and records a successful run, in one
    /// transaction.
    /// </summary>
    /// <param name="paperId">The paper identifier.</param>
    /// <param name="storageKey">The object storage key that was indexed.</param>
    /// <param name="sourceLastModified">When the object was last modified (UTC), if known.</param>
    /// <param name="pageCount">The number of pages in the document.</param>
    /// <param name="chunks">The new chunks (may be empty).</param>
    /// <param name="indexedAt">When indexing finished (UTC).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Success, or a <c>ServiceUnavailable</c> failure when the database rejected the change.</returns>
    Task<Result> SaveIndexedAsync(
        string paperId, string storageKey, DateTime? sourceLastModified, int pageCount,
        IReadOnlyList<PastPaperTextChunk> chunks, DateTime indexedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the paper's chunks and records a permanent failure, in one transaction.
    /// </summary>
    /// <param name="paperId">The paper identifier.</param>
    /// <param name="storageKey">The object storage key that failed.</param>
    /// <param name="sourceLastModified">When the object was last modified (UTC), if known.</param>
    /// <param name="failedAt">When the attempt finished (UTC).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Success, or a <c>ServiceUnavailable</c> failure when the database rejected the change.</returns>
    Task<Result> SaveFailedAsync(
        string paperId, string storageKey, DateTime? sourceLastModified, DateTime failedAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// Records a transiently failed attempt (see <see cref="PastPaperIndexState.MarkAttempted"/>), creating a
    /// pending state for a paper that has none. Chunks are not touched.
    /// </summary>
    /// <param name="paperId">The paper identifier.</param>
    /// <param name="storageKey">The object storage key that was attempted.</param>
    /// <param name="attemptedAt">When the attempt finished (UTC).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Success, or a <c>ServiceUnavailable</c> failure when the database rejected the change.</returns>
    Task<Result> SaveAttemptAsync(
        string paperId, string storageKey, DateTime attemptedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the states and chunks of the given papers, in one transaction.
    /// </summary>
    /// <param name="paperIds">The paper identifiers.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of states removed, or a <c>ServiceUnavailable</c> failure.</returns>
    Task<Result<int>> RemoveAsync(IReadOnlyCollection<string> paperIds, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the best-ranked chunks matching <paramref name="query"/>, best first. The query is always sent
    /// as a parameter.
    /// </summary>
    /// <param name="query">The user's free-text query.</param>
    /// <param name="mode">How the query is interpreted.</param>
    /// <param name="paperIds">
    /// When not <c>null</c>, only chunks of these papers are considered (applied before the limit, so catalog
    /// filters never starve the result); <c>null</c> means every paper.
    /// </param>
    /// <param name="limit">The maximum number of matches.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The matches, or a <c>ServiceUnavailable</c> failure when the database cannot be queried.</returns>
    Task<Result<IReadOnlyList<PastPaperChunkMatch>>> SearchAsync(
        string query, PastPaperTextQueryMode mode, IReadOnlyCollection<string>? paperIds, int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns a highlighted snippet per chunk. Matched words are wrapped in
    /// <see cref="Search.PastPaperTextChunker.HighlightStart"/> and <see cref="Search.PastPaperTextChunker.HighlightEnd"/>;
    /// the snippet is plain text and must never be rendered as HTML.
    /// </summary>
    /// <param name="query">The query the chunks were found with.</param>
    /// <param name="mode">The mode the chunks were found with.</param>
    /// <param name="paperIds">The same paper restriction the chunks were found with, or <c>null</c>.</param>
    /// <param name="chunkIds">The chunks to summarise.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Snippets keyed by chunk identifier, or a <c>ServiceUnavailable</c> failure.</returns>
    Task<Result<IReadOnlyDictionary<Guid, string>>> GetSnippetsAsync(
        string query, PastPaperTextQueryMode mode, IReadOnlyCollection<string>? paperIds,
        IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the full text of the given chunks.
    /// </summary>
    /// <param name="chunkIds">The chunk identifiers.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Content keyed by chunk identifier, or a <c>ServiceUnavailable</c> failure.</returns>
    Task<Result<IReadOnlyDictionary<Guid, string>>> GetContentsAsync(
        IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken);
}
