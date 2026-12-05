using Microsoft.Extensions.DependencyInjection;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Persistence;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Extensions;

/// <summary>
/// Extension methods for registering past paper catalog, upload, thumbnail, and text index services.
/// </summary>
public static class ServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Adds the past paper catalog, upload, thumbnail, and text index services. Requires file storage, caching, auditing,
        /// the user context, and <see cref="TimeProvider"/> to be registered, the
        /// <see cref="ThumbnailRendererOptions.SectionName"/> configuration section, plus an
        /// <see cref="IPastPaperThumbnailQueue"/> and an <see cref="IPastPaperIndexQueue"/> (registered by
        /// <c>AddJobScheduling</c>) and an <see cref="Application.Features.Chat.IChatCompletionService"/>
        /// (registered by <c>AddChatCompletionServices</c>).
        /// </summary>
        /// <returns>The service collection for chaining.</returns>
        public IServiceCollection AddPastPaperServices()
        {
            services.AddScoped<PastPaperService>();
            services.AddScoped<IPastPaperService>(sp => sp.GetRequiredService<PastPaperService>());
            services.AddScoped<IPastPaperCatalogSource>(sp => sp.GetRequiredService<PastPaperService>());
            services.AddScoped<IPastPaperSearchService, PastPaperSearchService>();
            services.AddScoped<IPastPaperAskService, PastPaperAskService>();
            services.AddScoped<IPastPaperAdminService, PastPaperAdminService>();
            services.AddScoped<IPastPaperThumbnailService, PastPaperThumbnailService>();
            services.AddScoped<IPastPaperIndexRepository, PastPaperIndexRepository>();
            services.AddScoped<IPastPaperIndexService, PastPaperIndexService>();
            services.AddOptions<ThumbnailRendererOptions>()
                .BindConfiguration(ThumbnailRendererOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();
            services.AddSingleton<IPdfThumbnailRenderer, ProcessPdfThumbnailRenderer>();
            services.AddSingleton<IPdfTextExtractor, ProcessPdfTextExtractor>();
            return services;
        }
    }
}
