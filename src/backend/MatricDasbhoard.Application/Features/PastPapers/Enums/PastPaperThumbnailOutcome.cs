namespace MatricDasbhoard.Application.Features.PastPapers.Enums;

/// <summary>
/// The successful outcome of a past paper thumbnail generation request.
/// </summary>
public enum PastPaperThumbnailOutcome
{
    /// <summary>A thumbnail was rendered and stored.</summary>
    Generated = 0,

    /// <summary>A thumbnail already existed and was kept.</summary>
    AlreadyExists = 1,

    /// <summary>The paper is not a PDF, so no thumbnail is rendered.</summary>
    NotPdf = 2,

    /// <summary>
    /// An earlier attempt failed permanently (a failure marker exists), so the PDF was not rendered again.
    /// Pass <c>force</c> to retry.
    /// </summary>
    PreviouslyFailed = 3
}
