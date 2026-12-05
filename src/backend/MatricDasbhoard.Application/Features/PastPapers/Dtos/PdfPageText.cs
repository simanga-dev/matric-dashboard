namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// The text extracted from one PDF page.
/// </summary>
/// <param name="PageNumber">The one-based page number.</param>
/// <param name="Text">The extracted text, possibly empty.</param>
public sealed record PdfPageText(int PageNumber, string Text);
