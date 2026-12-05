namespace MatricDasbhoard.Application.Features.PastPapers.Enums;

/// <summary>
/// How a free-text query is turned into a full-text search condition.
/// </summary>
public enum PastPaperTextQueryMode
{
    /// <summary>
    /// Web search syntax: every term must match; quoted phrases, <c>or</c>, and <c>-term</c> are honoured.
    /// </summary>
    AllTerms = 0,

    /// <summary>Any single term may match. Used as a fallback so natural-language questions still find text.</summary>
    AnyTerm = 1
}
