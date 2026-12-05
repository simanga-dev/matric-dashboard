using JetBrains.Annotations;
using MatricDasbhoard.Application.Features.PastPapers.Enums;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.AskPastPapers;

/// <summary>
/// A question to answer from past paper content, with optional filters limiting which papers are used.
/// </summary>
public class AskPastPapersRequest
{
    /// <summary>The question (5-500 characters).</summary>
    public string Question { get; [UsedImplicitly] init; } = string.Empty;

    /// <summary>Optional exact subject name (case-insensitive), as returned by the facets endpoint.</summary>
    public string? Subject { get; [UsedImplicitly] init; }

    /// <summary>Optional year the paper was written.</summary>
    public int? Year { get; [UsedImplicitly] init; }

    /// <summary>Optional examination sitting.</summary>
    public PastPaperSession? Session { get; [UsedImplicitly] init; }

    /// <summary>Optional grade (10, 11, or 12).</summary>
    public int? Grade { get; [UsedImplicitly] init; }

    /// <summary>Optional language. English and Afrikaans also include bilingual papers.</summary>
    public PastPaperLanguage? Language { get; [UsedImplicitly] init; }

    /// <summary>Optional paper number (1-4).</summary>
    public int? PaperNumber { get; [UsedImplicitly] init; }

    /// <summary>Optional document kind (for example Memo to answer from marking guidelines).</summary>
    public PastPaperKind? Kind { get; [UsedImplicitly] init; }
}
