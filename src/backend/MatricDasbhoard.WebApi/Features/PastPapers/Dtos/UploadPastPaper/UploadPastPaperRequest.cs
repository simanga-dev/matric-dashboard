using JetBrains.Annotations;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.UploadPastPaper;

/// <summary>
/// Represents a multipart request to upload a PDF past paper. <see cref="File"/>, <see cref="Subject"/>,
/// <see cref="Year"/>, and <see cref="Session"/> are required: a missing or unparseable value is rejected
/// with 400 during model binding, before the validator runs.
/// </summary>
[UsedImplicitly]
public class UploadPastPaperRequest
{
    /// <summary>
    /// The PDF file (at most 50 MB). The content must start with the <c>%PDF-</c> signature.
    /// </summary>
    public required IFormFile File { get; init; }

    /// <summary>
    /// The canonical subject name (e.g. "Mathematics"), matched case-insensitively.
    /// </summary>
    public string Subject { get; init; } = string.Empty;

    /// <summary>
    /// The year the paper was written, from 2000 up to next year.
    /// </summary>
    [BindRequired]
    public int Year { get; init; }

    /// <summary>
    /// The examination sitting, by name (e.g. "November", "MayJune").
    /// </summary>
    [BindRequired]
    public PastPaperSession Session { get; init; }

    /// <summary>
    /// Optional display name without extension (at most 150 characters). Defaults to the uploaded
    /// file's name. A session and year marker (e.g. "Nov 2025") is appended when the name does not
    /// already identify the sitting.
    /// </summary>
    public string? FileName { get; init; }
}
