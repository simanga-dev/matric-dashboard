using MatricDasbhoard.Application.Features.Chat;
using MatricDasbhoard.Infrastructure.Features.Chat.Options;
using MatricDasbhoard.Infrastructure.Features.Chat.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Infrastructure.Features.Chat.Extensions;

/// <summary>
/// Extension methods for registering the chat completion (large language model) client.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>The most bytes read from a completion reply.</summary>
    internal const long MaxResponseBytes = 1024 * 1024;

    extension(IServiceCollection services)
    {
        /// <summary>
        /// Adds the DeepSeek <see cref="IChatCompletionService"/> with its <see cref="DeepSeekOptions"/>. An empty
        /// API key is allowed (the service then reports itself unconfigured); every other setting is validated on
        /// start. The typed client has the default resilience handler removed: a paid completion must never be
        /// retried automatically, and the service applies its own timeout.
        /// </summary>
        /// <returns>The service collection for chaining.</returns>
        public IServiceCollection AddChatCompletionServices()
        {
            services.AddOptions<DeepSeekOptions>()
                .BindConfiguration(DeepSeekOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            // RemoveAllResilienceHandlers is the supported opt-out from the standard resilience handler that
            // ServiceDefaults adds to every client, but it is flagged experimental (EXTEXP0001). Suppressed here only.
#pragma warning disable EXTEXP0001
            services.AddHttpClient<IChatCompletionService, DeepSeekChatCompletionService>((sp, client) =>
                {
                    var settings = sp.GetRequiredService<IOptions<DeepSeekOptions>>().Value;
                    // Outer safety net only; the service cancels at TimeoutSeconds and maps it to 503.
                    client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds + 10);
                    client.MaxResponseContentBufferSize = MaxResponseBytes;
                })
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false
                })
                .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

            return services;
        }
    }
}
