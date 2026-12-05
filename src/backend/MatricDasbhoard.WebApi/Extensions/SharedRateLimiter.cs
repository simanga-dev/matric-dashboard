using System.Threading.RateLimiting;

namespace MatricDasbhoard.WebApi.Extensions;

/// <summary>
/// Lets one <see cref="RateLimiter"/> be chained into every partition of a partitioned policy (for example a
/// global ceiling shared by all users) without being owned by any of them: disposing this wrapper, which the
/// partitioned limiter does when it reaps an idle partition, leaves the shared limiter intact.
/// </summary>
/// <param name="inner">The shared limiter. Owned by the caller.</param>
internal sealed class SharedRateLimiter(RateLimiter inner) : RateLimiter
{
    /// <inheritdoc />
    public override TimeSpan? IdleDuration => inner.IdleDuration;

    /// <inheritdoc />
    public override RateLimiterStatistics? GetStatistics() => inner.GetStatistics();

    /// <inheritdoc />
    protected override RateLimitLease AttemptAcquireCore(int permitCount) => inner.AttemptAcquire(permitCount);

    /// <inheritdoc />
    protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
        inner.AcquireAsync(permitCount, cancellationToken);

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        // The shared limiter outlives every partition; it is not disposed here.
    }

    /// <inheritdoc />
    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
