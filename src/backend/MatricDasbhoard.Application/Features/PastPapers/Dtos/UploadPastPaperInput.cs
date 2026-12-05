using MatricDasbhoard.Application.Features.PastPapers.Enums;

namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// A PDF past paper to add to the catalog.
/// </summary>
/// <param name="Content">
/// The file content. Must be seekable (the PDF signature is read and the stream rewound before
/// upload). Owned and disposed by the caller.
/// </param>
/// <param name="ContentLength">The file size in bytes.</param>
/// <param name="UploadedFileName">The client supplied filename of the uploaded file (untrusted).</param>
/// <param name="Subject">The canonical subject name (matched case-insensitively).</param>
/// <param name="Year">The year the paper was written.</param>
/// <param name="Session">The examination sitting.</param>
/// <param name="FileName">
/// Optional display name without extension. Defaults to the uploaded file's name without extension.
/// </param>
public record UploadPastPaperInput(
    Stream Content,
    long ContentLength,
    string UploadedFileName,
    string Subject,
    int Year,
    PastPaperSession Session,
    string? FileName
);
