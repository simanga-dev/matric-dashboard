namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A piece of past paper text retrieved to ground an answer.
/// </summary>
/// <param name="Paper">The paper's catalog metadata.</param>
/// <param name="PageNumber">The one-based page the text comes from.</param>
/// <param name="Content">The chunk text (untrusted document content).</param>
public sealed record PastPaperSourceChunk(PastPaperOutput Paper, int PageNumber, string Content);
