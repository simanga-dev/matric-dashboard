namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A stored chunk that matches a full-text query, without its text.
/// </summary>
/// <param name="ChunkId">The chunk identifier, used to fetch snippets or content.</param>
/// <param name="PaperId">The paper identifier.</param>
/// <param name="PageNumber">The one-based page the chunk comes from.</param>
/// <param name="Rank">The relevance rank (higher is better).</param>
public sealed record PastPaperChunkMatch(Guid ChunkId, string PaperId, int PageNumber, double Rank);
