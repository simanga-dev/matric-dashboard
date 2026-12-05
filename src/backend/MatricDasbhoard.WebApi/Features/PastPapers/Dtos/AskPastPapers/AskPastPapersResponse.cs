using JetBrains.Annotations;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.AskPastPapers;

/// <summary>
/// A generated answer grounded in past paper content.
/// </summary>
[UsedImplicitly]
public class AskPastPapersResponse
{
    /// <summary>
    /// The answer as plain text (render as text, never HTML). Sources are cited as [n], matching
    /// <see cref="PastPaperCitationResponse.Index"/>. When nothing relevant is indexed, a fixed message is
    /// returned with no citations.
    /// </summary>
    public string Answer { get; init; } = string.Empty;

    /// <summary>The sources cited in the answer, ordered by index.</summary>
    public IReadOnlyList<PastPaperCitationResponse> Citations { get; init; } = [];
}

/// <summary>
/// A source cited in an answer.
/// </summary>
[UsedImplicitly]
public class PastPaperCitationResponse
{
    /// <summary>The n in the answer's [n] markers.</summary>
    public int Index { get; init; }

    /// <summary>The cited paper, in the same shape as the list endpoint.</summary>
    public PastPaperResponse Paper { get; init; } = new();

    /// <summary>The one-based page of the cited text.</summary>
    public int PageNumber { get; init; }
}
