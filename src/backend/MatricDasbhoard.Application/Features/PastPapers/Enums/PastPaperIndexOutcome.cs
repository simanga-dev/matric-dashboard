namespace MatricDasbhoard.Application.Features.PastPapers.Enums;

/// <summary>
/// The successful outcome of a past paper text indexing request.
/// </summary>
public enum PastPaperIndexOutcome
{
    /// <summary>The text was extracted and the paper's chunks were replaced.</summary>
    Indexed = 0,

    /// <summary>The index already describes the stored object, so nothing was done.</summary>
    AlreadyIndexed = 1,

    /// <summary>The paper is not a PDF, so it has no text to index.</summary>
    NotPdf = 2,

    /// <summary>
    /// An earlier attempt on the same stored object failed permanently, so it was not tried again. Pass
    /// <c>force</c> to retry.
    /// </summary>
    PreviouslyFailed = 3
}
