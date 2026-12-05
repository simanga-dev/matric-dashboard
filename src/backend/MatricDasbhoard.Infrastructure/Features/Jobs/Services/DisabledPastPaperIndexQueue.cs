using MatricDasbhoard.Application.Features.PastPapers;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.Services;

/// <summary>
/// Used when <c>JobScheduling:Enabled</c> is <c>false</c>: nothing is queued, and the paper stays out of
/// content search until it is indexed another way.
/// </summary>
internal sealed class DisabledPastPaperIndexQueue(
    ILogger<DisabledPastPaperIndexQueue> logger) : IPastPaperIndexQueue
{
    /// <inheritdoc />
    public void Enqueue(string paperKey) =>
        logger.LogInformation("Job scheduling is disabled; no text index job queued for '{Key}'", paperKey);
}
