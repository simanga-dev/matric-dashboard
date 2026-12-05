namespace MatricDasbhoard.WebApi.Shared;

/// <summary>
/// Rate limit policy names for use with <c>[EnableRateLimiting]</c> attributes.
/// Each constant maps to a policy registered in <see cref="Extensions.RateLimiterExtensions"/>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>
    /// Stricter limit for registration, partitioned by IP address.
    /// </summary>
    public const string Registration = "registration";

    /// <summary>
    /// Stricter limit for login and token refresh, partitioned by IP address.
    /// </summary>
    public const string Auth = "auth";

    /// <summary>
    /// Stricter limit for password changes and account deletion, partitioned by authenticated user.
    /// </summary>
    public const string Sensitive = "sensitive";

    /// <summary>
    /// Stricter limit for state-changing admin and job management operations, partitioned by authenticated user.
    /// </summary>
    public const string AdminMutations = "admin-mutations";

    /// <summary>
    /// Limit for public past paper file downloads, partitioned by IP address.
    /// </summary>
    public const string PastPaperFiles = "past-paper-files";

    /// <summary>
    /// Limit for authenticated past paper uploads: a fixed window chained with a concurrency limit,
    /// partitioned by authenticated user.
    /// </summary>
    public const string PastPaperUploads = "past-paper-uploads";

    /// <summary>
    /// Limit for public past paper content search, partitioned by IP address.
    /// </summary>
    public const string PastPaperSearch = "past-paper-search";

    /// <summary>
    /// Strict limit for authenticated past paper question answering (each call costs money), partitioned by
    /// authenticated user.
    /// </summary>
    public const string PastPaperAsk = "past-paper-ask";
}
