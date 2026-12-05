using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MatricDasbhoard.Application.Features.Jobs;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Infrastructure.Features.Jobs.Examples;
using MatricDasbhoard.Infrastructure.Features.Jobs.Options;
using MatricDasbhoard.Infrastructure.Features.Jobs.RecurringJobs;
using MatricDasbhoard.Infrastructure.Features.Jobs.Services;

namespace MatricDasbhoard.Infrastructure.Features.Jobs.Extensions;

/// <summary>
/// Extension methods for registering Hangfire job scheduling services.
/// </summary>
public static class ServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Registers Hangfire with PostgreSQL storage and all job-related services.
        /// <para>
        /// Uses the same <c>ConnectionStrings:Database</c> connection string as the main database.
        /// Hangfire will automatically create its schema in a <c>hangfire</c> schema on first startup.
        /// </para>
        /// <para>
        /// When <c>JobScheduling:Enabled</c> is <c>false</c>, skips Hangfire registration entirely.
        /// The admin API endpoints will still be reachable but will return empty results, and past paper
        /// thumbnail generation and text indexing are not queued after uploads.
        /// </para>
        /// </summary>
        /// <param name="configuration">The application configuration for reading connection strings.</param>
        /// <returns>The service collection for chaining.</returns>
        public IServiceCollection AddJobScheduling(IConfiguration configuration)
        {
            services.AddOptions<JobSchedulingOptions>()
                .BindConfiguration(JobSchedulingOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            var options = configuration
                .GetSection(JobSchedulingOptions.SectionName)
                .Get<JobSchedulingOptions>() ?? new JobSchedulingOptions();

            if (!options.Enabled)
            {
                services.AddSingleton<IPastPaperThumbnailQueue, DisabledPastPaperThumbnailQueue>();
                services.AddSingleton<IPastPaperIndexQueue, DisabledPastPaperIndexQueue>();
                return services;
            }

            var connectionString = configuration.GetConnectionString("Database");

            services.AddHangfire(config => config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UsePostgreSqlStorage(o =>
                    o.UseNpgsqlConnection(connectionString)));

            services.AddHangfireServer(serverOptions =>
            {
                serverOptions.WorkerCount = options.WorkerCount;
                serverOptions.ServerTimeout = TimeSpan.FromMinutes(5);
                serverOptions.ShutdownTimeout = TimeSpan.FromSeconds(30);
            });

            // PDF child-process work (thumbnails and text indexing) gets its own single-worker server, so a burst
            // of uploads queues up here instead of tying up the default workers.
            services.AddHangfireServer(serverOptions =>
            {
                serverOptions.ServerName = $"{Environment.MachineName}:{PastPaperThumbnailJob.QueueName}";
                serverOptions.Queues = [PastPaperThumbnailJob.QueueName];
                serverOptions.WorkerCount = 1;
                serverOptions.ServerTimeout = TimeSpan.FromMinutes(5);
                serverOptions.ShutdownTimeout = TimeSpan.FromSeconds(30);
            });

            // Register recurring job definitions - add new jobs here.
            services.AddScoped<ExpiredRefreshTokenCleanupJob>();
            services.AddScoped<IRecurringJobDefinition>(sp =>
                sp.GetRequiredService<ExpiredRefreshTokenCleanupJob>());

            services.AddScoped<ExpiredEmailTokenCleanupJob>();
            services.AddScoped<IRecurringJobDefinition>(sp =>
                sp.GetRequiredService<ExpiredEmailTokenCleanupJob>());

            services.AddScoped<ExpiredTwoFactorChallengeCleanupJob>();
            services.AddScoped<IRecurringJobDefinition>(sp =>
                sp.GetRequiredService<ExpiredTwoFactorChallengeCleanupJob>());

            services.AddScoped<PastPaperThumbnailBackfillJob>();
            services.AddScoped<IRecurringJobDefinition>(sp =>
                sp.GetRequiredService<PastPaperThumbnailBackfillJob>());

            services.AddScoped<PastPaperIndexBackfillJob>();
            services.AddScoped<IRecurringJobDefinition>(sp =>
                sp.GetRequiredService<PastPaperIndexBackfillJob>());

            // Register fire-and-forget job classes - Hangfire resolves them from DI when executed.
            // Example: backgroundJobClient.Enqueue<ExampleFireAndForgetJob>(job => job.ExecuteAsync("hello"));
            services.AddScoped<ExampleFireAndForgetJob>();
            services.AddScoped<PastPaperThumbnailJob>();
            services.AddScoped<IPastPaperThumbnailQueue, HangfirePastPaperThumbnailQueue>();
            services.AddScoped<PastPaperIndexJob>();
            services.AddScoped<IPastPaperIndexQueue, HangfirePastPaperIndexQueue>();

            services.AddScoped<IJobManagementService, JobManagementService>();

            return services;
        }
    }
}
