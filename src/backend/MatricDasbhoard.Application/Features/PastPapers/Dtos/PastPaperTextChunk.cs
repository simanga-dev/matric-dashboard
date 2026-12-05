namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A normalised piece of a past paper's text, ready to be stored in the search index.
/// </summary>
/// <param name="PageNumber">The one-based page the text comes from.</param>
/// <param name="ChunkIndex">The zero-based position of the chunk within the paper.</param>
/// <param name="Content">The normalised chunk text.</param>
public sealed record PastPaperTextChunk(int PageNumber, int ChunkIndex, string Content);
