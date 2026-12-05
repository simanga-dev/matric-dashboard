namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// The result of a thumbnail backfill run over the past paper catalog.
/// </summary>
/// <param name="Generated">Thumbnails rendered and stored during the run.</param>
/// <param name="Skipped">PDFs that already had a thumbnail.</param>
/// <param name="Failed">PDFs whose thumbnail could not be generated.</param>
/// <param name="Cancelled"><c>true</c> when the run stopped early because it was cancelled.</param>
public sealed record PastPaperThumbnailBackfillOutput(int Generated, int Skipped, int Failed, bool Cancelled);
