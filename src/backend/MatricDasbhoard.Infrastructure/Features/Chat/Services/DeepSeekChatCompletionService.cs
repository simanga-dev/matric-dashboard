using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatricDasbhoard.Application.Features.Chat;
using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Application.Features.Chat.Enums;
using MatricDasbhoard.Infrastructure.Features.Chat.Options;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Infrastructure.Features.Chat.Services;

/// <summary>
/// Calls the DeepSeek OpenAI-compatible <c>POST {BaseUrl}/chat/completions</c> endpoint with a typed
/// <see cref="HttpClient"/> and System.Text.Json.
/// <para>
/// Every failure (not configured, non-success status, timeout, network error, empty or malformed reply) maps to
/// a <c>ServiceUnavailable</c> result; only caller cancellation propagates. The client has no automatic retries
/// (each call costs money; see <c>AddChatCompletionServices</c>). Logs contain only status codes and latency,
/// never the API key, prompts, or replies.
/// </para>
/// </summary>
internal sealed class DeepSeekChatCompletionService(
    HttpClient httpClient,
    IOptions<DeepSeekOptions> options,
    TimeProvider timeProvider,
    ILogger<DeepSeekChatCompletionService> logger) : IChatCompletionService
{
    /// <summary>A low temperature keeps answers close to the sources.</summary>
    internal const double Temperature = 0.2;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <inheritdoc />
    public bool IsConfigured => options.Value.IsConfigured;

    /// <inheritdoc />
    public async Task<Result<string>> CompleteAsync(
        IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            logger.LogWarning("DeepSeek completion skipped: disabled or no API key is configured");
            return Result<string>.Failure(ErrorMessages.PastPapers.AskNotConfigured, ErrorType.ServiceUnavailable);
        }

        var payload = new CompletionRequest(
            settings.Model,
            messages.Select(m => new CompletionMessage(RoleName(m.Role), m.Content)).ToList(),
            settings.MaxTokens,
            Temperature,
            Stream: false);

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.ChatCompletionsUri());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = JsonContent.Create(payload, options: JsonOptions);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        var started = timeProvider.GetTimestamp();
        try
        {
            using var response = await httpClient.SendAsync(request, timeout.Token);
            var elapsedMs = (long)timeProvider.GetElapsedTime(started).TotalMilliseconds;
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("DeepSeek completion failed with status {StatusCode} after {ElapsedMs} ms",
                    (int)response.StatusCode, elapsedMs);
                return Unavailable();
            }

            var body = await response.Content.ReadFromJsonAsync<CompletionResponse>(JsonOptions, timeout.Token);
            var content = body?.Choices?.FirstOrDefault()?.Message?.Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                logger.LogWarning("DeepSeek completion returned no content (status {StatusCode}, {ElapsedMs} ms)",
                    (int)response.StatusCode, elapsedMs);
                return Unavailable();
            }

            logger.LogInformation("DeepSeek completion succeeded with status {StatusCode} in {ElapsedMs} ms",
                (int)response.StatusCode, elapsedMs);
            return Result<string>.Success(content.Trim());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("DeepSeek completion timed out after {TimeoutSeconds} s", settings.TimeoutSeconds);
            return Unavailable();
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("DeepSeek completion request failed ({Error}, status {StatusCode}) after {ElapsedMs} ms",
                ex.HttpRequestError, (int?)ex.StatusCode,
                (long)timeProvider.GetElapsedTime(started).TotalMilliseconds);
            return Unavailable();
        }
        catch (JsonException)
        {
            logger.LogWarning("DeepSeek completion returned malformed JSON after {ElapsedMs} ms",
                (long)timeProvider.GetElapsedTime(started).TotalMilliseconds);
            return Unavailable();
        }
    }

    private static Result<string> Unavailable() =>
        Result<string>.Failure(ErrorMessages.PastPapers.AskUnavailable, ErrorType.ServiceUnavailable);

    private static string RoleName(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.Assistant => "assistant",
        _ => "user"
    };

    /// <summary>The request body of the chat completions endpoint.</summary>
    private sealed record CompletionRequest(
        string Model,
        IReadOnlyList<CompletionMessage> Messages,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        double Temperature,
        bool Stream);

    /// <summary>A message in the request or the reply.</summary>
    private sealed record CompletionMessage(string? Role, string? Content);

    /// <summary>The subset of the reply body that is read.</summary>
    private sealed record CompletionResponse(IReadOnlyList<CompletionChoice>? Choices);

    /// <summary>A reply choice.</summary>
    private sealed record CompletionChoice(CompletionMessage? Message);
}
