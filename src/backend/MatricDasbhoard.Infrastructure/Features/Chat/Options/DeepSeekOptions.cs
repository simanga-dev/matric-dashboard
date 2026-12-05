using System.ComponentModel.DataAnnotations;

namespace MatricDasbhoard.Infrastructure.Features.Chat.Options;

/// <summary>
/// Configuration for the DeepSeek chat completion API (OpenAI-compatible), used to answer past paper questions.
/// Maps to the "DeepSeek" section in appsettings.json.
/// </summary>
public sealed class DeepSeekOptions : IValidatableObject
{
    public const string SectionName = "DeepSeek";

    /// <summary>
    /// Gets or sets whether the language model may be called. Set to <c>false</c> (env var
    /// <c>DeepSeek__Enabled=false</c>) as a kill switch: the ask endpoint then returns 503 without contacting the
    /// provider, even when a key is configured.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Gets or sets the API key. Optional: when empty the API still starts and the ask endpoint returns 503.
    /// Supply it through the <c>DeepSeek__ApiKey</c> environment variable or a secret store, never in committed
    /// configuration. Never logged.
    /// </summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets the API base URL. Must be an absolute HTTPS URL (plain HTTP is accepted only for loopback
    /// hosts, for local testing). Requests go to <c>{BaseUrl}/chat/completions</c>.
    /// </summary>
    [Required]
    public string BaseUrl { get; init; } = "https://api.deepseek.com";

    /// <summary>
    /// Gets or sets the model name.
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Model { get; init; } = "deepseek-chat";

    /// <summary>
    /// Gets or sets the hard limit, in seconds, for one completion. On expiry the request is cancelled and the
    /// caller gets a 503.
    /// </summary>
    [Range(5, 300)]
    public int TimeoutSeconds { get; init; } = 60;

    /// <summary>
    /// Gets or sets the most tokens the model may generate per answer (bounds cost and latency).
    /// </summary>
    [Range(64, 8192)]
    public int MaxTokens { get; init; } = 1024;

    /// <summary>
    /// Gets whether the language model may be called: <see cref="Enabled"/> and an API key is configured.
    /// </summary>
    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(ApiKey);

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            yield break; // Reported by [Required].
        }

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            yield return new ValidationResult(
                "BaseUrl must be an absolute https URL without credentials, query, or fragment (http only for loopback).",
                [nameof(BaseUrl)]);
        }
    }

    /// <summary>
    /// Returns the chat completions endpoint for <see cref="BaseUrl"/>.
    /// </summary>
    /// <returns>The absolute endpoint URI.</returns>
    public Uri ChatCompletionsUri() => new(new Uri(BaseUrl.TrimEnd('/') + "/"), "chat/completions");
}
