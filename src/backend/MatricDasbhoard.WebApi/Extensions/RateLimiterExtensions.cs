using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MatricDasbhoard.WebApi.Options;
using MatricDasbhoard.WebApi.Shared;

namespace MatricDasbhoard.WebApi.Extensions;

/// <summary>
/// Extension methods for registering rate limiting with global and per-endpoint fixed-window policies.
/// </summary>
internal static class RateLimiterExtensions
{
    /// <summary>
    /// Guard flag to emit the anonymous-fallback warning at most once per application lifetime.
    /// A null <c>RemoteIpAddress</c> typically means the <c>ForwardedHeaders</c> middleware is misconfigured
    /// when running behind a reverse proxy.
    /// </summary>
    private static volatile bool _anonymousFallbackWarned;
    /// <summary>
    /// Registers rate limiting services with a global fixed-window limiter and per-endpoint policies.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration for reading rate limiting options.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(opt =>
        {
            var rateLimitOptions = configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
                                      ?? throw new InvalidOperationException("Rate limiting options are not configured properly.");

            ConfigureGlobalLimiter(opt, rateLimitOptions.Global);
            ConfigureOnRejected(opt);

            AddIpPolicy(opt, RateLimitPolicies.Registration, rateLimitOptions.Registration);
            AddIpPolicy(opt, RateLimitPolicies.Auth, rateLimitOptions.Auth);
            AddUserPolicy(opt, RateLimitPolicies.Sensitive, rateLimitOptions.Sensitive);
            AddUserPolicy(opt, RateLimitPolicies.AdminMutations, rateLimitOptions.AdminMutations);
            AddPastPaperFilesPolicy(opt, rateLimitOptions.PastPaperFiles);
            AddPastPaperUploadsPolicy(opt, rateLimitOptions.PastPaperUploads);
            AddPastPaperSearchPolicy(opt, rateLimitOptions.PastPaperSearch);
            AddPastPaperAskPolicy(opt, rateLimitOptions.PastPaperAsk);
        });

        return services;
    }

    /// <summary>
    /// Configures the global fixed-window rate limiter partitioned by authenticated user or IP address.
    /// </summary>
    private static void ConfigureGlobalLimiter(RateLimiterOptions options,
        RateLimitingOptions.GlobalLimitOptions globalOptions)
    {
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var partitionKey = context.User.Identity?.Name
                               ?? ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey,
                _ => CreateFixedWindowOptions(globalOptions));
        });
    }

    /// <summary>
    /// Configures the rejection handler that returns a JSON <see cref="ProblemDetails"/> with retry-after headers.
    /// </summary>
    private static void ConfigureOnRejected(RateLimiterOptions options)
    {
        options.OnRejected = async (context, token) =>
        {
            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

            var retryAfterSeconds = 60;

            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                retryAfterSeconds = (int)Math.Ceiling(retryAfter.TotalSeconds);
                var timeProvider = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                context.HttpContext.Response.Headers["X-RateLimit-Reset"] =
                    timeProvider.GetUtcNow().Add(retryAfter).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            }

            context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

            var problemDetailsService = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
            await problemDetailsService.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context.HttpContext,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too Many Requests",
                    Detail = $"Too many requests. Please try again in {retryAfterSeconds} seconds."
                }
            });
        };
    }

    /// <summary>
    /// Adds a fixed-window rate limit policy partitioned by client IP address.
    /// Suitable for unauthenticated endpoints (login, registration, token refresh).
    /// </summary>
    private static void AddIpPolicy(RateLimiterOptions options, string policyName,
        RateLimitingOptions.FixedWindowPolicyOptions policyOptions)
    {
        options.AddPolicy(policyName, context =>
        {
            var partitionKey = ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey,
                _ => CreateFixedWindowOptions(policyOptions));
        });
    }

    /// <summary>
    /// Adds a fixed-window rate limit policy partitioned by authenticated user identity,
    /// falling back to client IP address when the user is not authenticated.
    /// Suitable for authenticated endpoints (admin mutations, sensitive operations).
    /// </summary>
    private static void AddUserPolicy(RateLimiterOptions options, string policyName,
        RateLimitingOptions.FixedWindowPolicyOptions policyOptions)
    {
        options.AddPolicy(policyName, context =>
        {
            var partitionKey = context.User.Identity?.Name
                               ?? ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey,
                _ => CreateFixedWindowOptions(policyOptions));
        });
    }

    /// <summary>
    /// Adds the past paper file policy: a fixed-window limit chained with a concurrency limit, both
    /// partitioned by client IP address. The concurrency lease is held until the response body has been
    /// streamed, so one client cannot hold many slow downloads open at once.
    /// </summary>
    private static void AddPastPaperFilesPolicy(RateLimiterOptions options,
        RateLimitingOptions.PastPaperFilesLimitOptions policyOptions)
    {
        options.AddPolicy(RateLimitPolicies.PastPaperFiles, context =>
        {
            var partitionKey = ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.Get(partitionKey, _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(CreateFixedWindowOptions(policyOptions)),
                new ConcurrencyLimiter(new ConcurrencyLimiterOptions
                {
                    PermitLimit = policyOptions.ConcurrentStreamLimit,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                })));
        });
    }

    /// <summary>
    /// Adds the past paper upload policy: a fixed-window limit chained with a concurrency limit, both
    /// partitioned by authenticated user (falling back to client IP address). The concurrency lease is held
    /// for the whole request, so one user cannot run many large uploads in parallel.
    /// </summary>
    private static void AddPastPaperUploadsPolicy(RateLimiterOptions options,
        RateLimitingOptions.PastPaperUploadsLimitOptions policyOptions)
    {
        options.AddPolicy(RateLimitPolicies.PastPaperUploads, context =>
        {
            var partitionKey = context.User.Identity?.Name
                               ?? ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.Get(partitionKey, _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(CreateFixedWindowOptions(policyOptions)),
                new ConcurrencyLimiter(new ConcurrencyLimiterOptions
                {
                    PermitLimit = policyOptions.ConcurrentUploadLimit,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                })));
        });
    }

    /// <summary>
    /// Adds the past paper search policy: a fixed window per client IP address chained with a concurrency limit
    /// shared by every partition, so the number of full-text queries in flight stays bounded whatever the number
    /// of client addresses.
    /// </summary>
    private static void AddPastPaperSearchPolicy(RateLimiterOptions options,
        RateLimitingOptions.PastPaperSearchLimitOptions policyOptions)
    {
        var global = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = policyOptions.GlobalConcurrentLimit,
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });

        options.AddPolicy(RateLimitPolicies.PastPaperSearch, context =>
        {
            var partitionKey = ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.Get(partitionKey, _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(CreateFixedWindowOptions(policyOptions)),
                new SharedRateLimiter(global)));
        });
    }

    /// <summary>
    /// Adds the past paper question policy: per user (falling back to client IP address), a fixed window chained
    /// with a concurrency limit, then a global one-day ceiling shared by every partition. The global limiter is
    /// last so a request rejected by a user's own limits never spends a global permit.
    /// </summary>
    private static void AddPastPaperAskPolicy(RateLimiterOptions options,
        RateLimitingOptions.PastPaperAskLimitOptions policyOptions)
    {
        var global = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = policyOptions.GlobalPermitsPerDay,
            Window = TimeSpan.FromDays(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });

        options.AddPolicy(RateLimitPolicies.PastPaperAsk, context =>
        {
            var partitionKey = context.User.Identity?.Name
                               ?? ClientAddressKey(context.Connection.RemoteIpAddress);

            if (partitionKey is null)
            {
                WarnAnonymousFallback(context);
                partitionKey = "anonymous";
            }

            return RateLimitPartition.Get(partitionKey, _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(CreateFixedWindowOptions(policyOptions)),
                new ConcurrencyLimiter(new ConcurrencyLimiterOptions
                {
                    PermitLimit = policyOptions.ConcurrentRequestLimit,
                    QueueLimit = 0,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                }),
                new SharedRateLimiter(global)));
        });
    }

    /// <summary>
    /// Creates <see cref="FixedWindowRateLimiterOptions"/> from a <see cref="RateLimitingOptions.FixedWindowPolicyOptions"/> configuration.
    /// </summary>
    private static FixedWindowRateLimiterOptions CreateFixedWindowOptions(
        RateLimitingOptions.FixedWindowPolicyOptions policyOptions)
    {
        return new FixedWindowRateLimiterOptions
        {
            PermitLimit = policyOptions.PermitLimit,
            Window = policyOptions.Window,
            QueueProcessingOrder = policyOptions.QueueProcessingOrder,
            QueueLimit = policyOptions.QueueLimit
        };
    }

    /// <summary>
    /// Returns the rate limit partition key for a client address. IPv6 clients are grouped by their /64 prefix,
    /// because one subscriber usually controls a whole /64 and could otherwise rotate through addresses to get a
    /// fresh bucket per request. IPv4-mapped IPv6 addresses are keyed as plain IPv4.
    /// </summary>
    /// <param name="address">The client address, after forwarded-header processing.</param>
    /// <returns>The key, or <c>null</c> when the address is unknown.</returns>
    internal static string? ClientAddressKey(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes).ToString() + "/64";
    }

    /// <summary>
    /// Emits a one-time warning when <c>RemoteIpAddress</c> is null.
    /// All rate-limited requests then share a single "anonymous" bucket, which is
    /// almost always a sign of misconfigured <c>ForwardedHeaders</c> middleware
    /// when running behind a reverse proxy.
    /// </summary>
    private static void WarnAnonymousFallback(HttpContext context)
    {
        if (_anonymousFallbackWarned)
        {
            return;
        }

        _anonymousFallbackWarned = true;

        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(RateLimiterExtensions));

        logger.LogWarning(
            "RemoteIpAddress is null — all unauthenticated requests share a single rate-limit bucket. " +
            "If running behind a reverse proxy, verify the ForwardedHeaders middleware is configured correctly");
    }
}
