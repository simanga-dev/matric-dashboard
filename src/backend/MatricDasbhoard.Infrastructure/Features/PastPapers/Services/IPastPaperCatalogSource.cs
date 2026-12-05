using MatricDasbhoard.Infrastructure.Features.PastPapers.Models;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Provides the cached past paper catalog to Infrastructure services that join their own data with it.
/// </summary>
internal interface IPastPaperCatalogSource
{
    /// <summary>
    /// Returns the cached catalog, building it on a miss. A catalog with
    /// <see cref="PastPaperCatalog.IsAvailable"/> set to <c>false</c> marks a storage failure.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The catalog.</returns>
    Task<PastPaperCatalog> GetCatalogAsync(CancellationToken cancellationToken);
}
