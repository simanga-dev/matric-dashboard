using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using JetBrains.Annotations;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.WebApi.Options;

/// <summary>
/// Root rate limiting configuration options.
/// Maps to the "RateLimiting" section in appsettings.json.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>
    /// Gets or sets the global rate limiter configuration.
    /// Applies a fixed-window limit across all endpoints, partitioned by authenticated user or IP address.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public GlobalLimitOptions Global { get; init; } = new();

    /// <summary>
    /// Gets or sets the registration endpoint rate limiter configuration.
    /// Applies a stricter fixed-window limit to prevent automated account creation, partitioned by IP address.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public RegistrationLimitOptions Registration { get; init; } = new();

    /// <summary>
    /// Gets or sets the authentication rate limiter configuration.
    /// Applies a stricter fixed-window limit to login and token refresh endpoints to prevent brute-force attacks,
    /// partitioned by IP address.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public AuthLimitOptions Auth { get; init; } = new();

    /// <summary>
    /// Gets or sets the sensitive operations rate limiter configuration.
    /// Applies a stricter fixed-window limit to password changes and account deletions,
    /// partitioned by authenticated user.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public SensitiveLimitOptions Sensitive { get; init; } = new();

    /// <summary>
    /// Gets or sets the admin mutations rate limiter configuration.
    /// Applies a stricter fixed-window limit to state-changing admin and job management operations,
    /// partitioned by authenticated user.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public AdminMutationsLimitOptions AdminMutations { get; init; } = new();

    /// <summary>
    /// Gets or sets the past paper file download rate limiter configuration.
    /// Applies a fixed-window limit to public past paper file streaming, partitioned by IP address.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public PastPaperFilesLimitOptions PastPaperFiles { get; init; } = new();

    /// <summary>
    /// Gets or sets the past paper upload rate limiter configuration.
    /// Applies a fixed-window limit and a concurrency limit to uploads, partitioned by authenticated user.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public PastPaperUploadsLimitOptions PastPaperUploads { get; init; } = new();

    /// <summary>
    /// Gets or sets the past paper content search rate limiter configuration.
    /// Applies a fixed-window limit to public full-text search, partitioned by IP address.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public PastPaperSearchLimitOptions PastPaperSearch { get; init; } = new();

    /// <summary>
    /// Gets or sets the past paper question answering rate limiter configuration.
    /// Applies a strict fixed-window limit to the paid language model endpoint, partitioned by authenticated user.
    /// </summary>
    [Required]
    [ValidateObjectMembers]
    public PastPaperAskLimitOptions PastPaperAsk { get; init; } = new();

    /// <summary>
    /// Base configuration for a fixed-window rate limit policy.
    /// Provides shared properties for permit limit, time window, queue behavior, and processing order.
    /// </summary>
    public abstract class FixedWindowPolicyOptions : IValidatableObject
    {
        /// <summary>
        /// Gets or sets the maximum number of requests permitted within the time window.
        /// Requests beyond this limit are either queued (up to <see cref="QueueLimit"/>) or immediately rejected with 429.
        /// </summary>
        [Range(1, 10000)]
        public int PermitLimit { get; [UsedImplicitly] init; }

        /// <summary>
        /// Gets or sets the time window duration for the rate limiter.
        /// Requests exceeding <see cref="PermitLimit"/> within this window are rejected or queued.
        /// Must be greater than zero.
        /// </summary>
        public TimeSpan Window { get; [UsedImplicitly] init; }

        /// <summary>
        /// Gets or sets the maximum number of requests to queue when the permit limit is exhausted.
        /// Defaults to 0 (no queuing — immediate rejection with 429).
        /// </summary>
        [Range(0, 1000)]
        public int QueueLimit { get; [UsedImplicitly] init; }

        /// <summary>
        /// Gets or sets the order in which queued requests are processed when permits become available.
        /// Defaults to <see cref="QueueProcessingOrder.OldestFirst"/>.
        /// </summary>
        public QueueProcessingOrder QueueProcessingOrder { get; [UsedImplicitly] init; } = QueueProcessingOrder.OldestFirst;

        /// <inheritdoc />
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (Window <= TimeSpan.Zero)
            {
                yield return new ValidationResult("Window must be greater than zero.", [nameof(Window)]);
            }
        }
    }

    /// <summary>
    /// Configuration options for the global fixed-window rate limiter.
    /// Applied to all endpoints before any per-endpoint policies.
    /// </summary>
    public sealed class GlobalLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Initializes default values for the global rate limiter.
        /// Defaults to 120 requests per 1 minute with no queuing.
        /// </summary>
        public GlobalLimitOptions()
        {
            PermitLimit = 120;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the registration endpoint fixed-window rate limiter.
    /// Defaults to 5 requests per 1 minute with no queuing.
    /// </summary>
    public sealed class RegistrationLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Initializes default values for the registration rate limiter.
        /// </summary>
        public RegistrationLimitOptions()
        {
            PermitLimit = 5;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the authentication fixed-window rate limiter.
    /// Applied to login and token refresh endpoints, partitioned by IP address.
    /// Defaults to 10 requests per 1 minute with no queuing.
    /// </summary>
    public sealed class AuthLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Initializes default values for the authentication rate limiter.
        /// </summary>
        public AuthLimitOptions()
        {
            PermitLimit = 10;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the sensitive operations fixed-window rate limiter.
    /// Applied to password changes and account deletions, partitioned by authenticated user.
    /// Defaults to 5 requests per 5 minutes with no queuing.
    /// </summary>
    public sealed class SensitiveLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Initializes default values for the sensitive operations rate limiter.
        /// </summary>
        public SensitiveLimitOptions()
        {
            PermitLimit = 5;
            Window = TimeSpan.FromMinutes(5);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the admin mutations fixed-window rate limiter.
    /// Applied to state-changing admin and job management endpoints, partitioned by authenticated user.
    /// Defaults to 30 requests per 1 minute with no queuing.
    /// </summary>
    public sealed class AdminMutationsLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Initializes default values for the admin mutations rate limiter.
        /// </summary>
        public AdminMutationsLimitOptions()
        {
            PermitLimit = 30;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the public past paper file download rate limiter: a fixed window
    /// chained with a concurrency limit, both partitioned by IP address.
    /// Defaults to 60 requests per 1 minute and 4 concurrent streams, with no queuing.
    /// </summary>
    public sealed class PastPaperFilesLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Gets or sets the maximum number of file streams a single client IP may have open at once.
        /// Requests beyond this limit are rejected with 429 until a stream completes.
        /// </summary>
        [Range(1, 1000)]
        public int ConcurrentStreamLimit { get; [UsedImplicitly] init; } = 4;

        /// <summary>
        /// Initializes default values for the past paper file download rate limiter.
        /// </summary>
        public PastPaperFilesLimitOptions()
        {
            PermitLimit = 60;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the past paper upload rate limiter: a fixed window chained with a
    /// concurrency limit, both partitioned by authenticated user. Uploads are buffered up to 50 MB each,
    /// so the concurrency limit bounds per-user memory and disk use.
    /// Defaults to 10 requests per 1 minute and 2 concurrent uploads, with no queuing.
    /// </summary>
    public sealed class PastPaperUploadsLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Gets or sets the maximum number of uploads a single user may have in flight at once.
        /// Requests beyond this limit are rejected with 429 until an upload completes.
        /// </summary>
        [Range(1, 100)]
        public int ConcurrentUploadLimit { get; [UsedImplicitly] init; } = 2;

        /// <summary>
        /// Initializes default values for the past paper upload rate limiter.
        /// </summary>
        public PastPaperUploadsLimitOptions()
        {
            PermitLimit = 10;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the public past paper content search rate limiter: a fixed window partitioned
    /// by IP address, chained with a concurrency limit shared by all clients. Each search runs full-text queries
    /// against the database, so it is stricter than the global limit and the shared limit bounds database load
    /// however many addresses a client uses.
    /// Defaults to 30 requests per 1 minute per address and 6 concurrent searches in total, with no queuing.
    /// </summary>
    public sealed class PastPaperSearchLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Gets or sets the most searches running at once across all clients (per API instance). Requests beyond
        /// it are rejected with 429 until a search completes.
        /// </summary>
        [Range(1, 1000)]
        public int GlobalConcurrentLimit { get; [UsedImplicitly] init; } = 6;

        /// <summary>
        /// Initializes default values for the past paper search rate limiter.
        /// </summary>
        public PastPaperSearchLimitOptions()
        {
            PermitLimit = 30;
            Window = TimeSpan.FromMinutes(1);
            QueueLimit = 0;
        }
    }

    /// <summary>
    /// Configuration options for the past paper question answering rate limiter. Every request calls a paid
    /// language model, so three limits are chained: a per-user fixed window, a per-user concurrency limit, and a
    /// global ceiling shared by all users over a rolling one-day window (per API instance; it restarts with the
    /// process). Defaults: 5 requests per 5 minutes per user, 1 concurrent request per user, 500 per day in total.
    /// </summary>
    public sealed class PastPaperAskLimitOptions : FixedWindowPolicyOptions
    {
        /// <summary>
        /// Gets or sets the most questions answered across all users per one-day window. Requests beyond it are
        /// rejected with 429 until the window resets, bounding the daily language model spend.
        /// </summary>
        [Range(1, 1_000_000)]
        public int GlobalPermitsPerDay { get; [UsedImplicitly] init; } = 500;

        /// <summary>
        /// Gets or sets how many questions a single user may have in flight at once.
        /// </summary>
        [Range(1, 10)]
        public int ConcurrentRequestLimit { get; [UsedImplicitly] init; } = 1;

        /// <summary>
        /// Initializes default values for the past paper question answering rate limiter.
        /// </summary>
        public PastPaperAskLimitOptions()
        {
            PermitLimit = 5;
            Window = TimeSpan.FromMinutes(5);
            QueueLimit = 0;
        }
    }
}
