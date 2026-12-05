namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// The result of one text index backfill run over the past paper catalog.
/// </summary>
/// <param name="Indexed">PDFs whose text was indexed during the run.</param>
/// <param name="Skipped">PDFs whose index was already current (indexed or permanently failed).</param>
/// <param name="Failed">PDFs that could not be indexed during the run.</param>
/// <param name="Removed">Index entries removed because their paper left the catalog.</param>
/// <param name="Remaining">PDFs still needing indexing after the run (left for the next run by the batch limit).</param>
/// <param name="Cancelled"><c>true</c> when the run stopped early because it was cancelled.</param>
public sealed record PastPaperIndexBackfillOutput(
    int Indexed, int Skipped, int Failed, int Removed, int Remaining, bool Cancelled);
