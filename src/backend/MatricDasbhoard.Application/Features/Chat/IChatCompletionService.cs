using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Application.Features.Chat;

/// <summary>
/// Generates text with a hosted large language model. Every call may cost money.
/// </summary>
public interface IChatCompletionService
{
    /// <summary>
    /// Gets whether the service is enabled and has credentials. When <c>false</c>, <see cref="CompleteAsync"/> always fails
    /// with <c>ServiceUnavailable</c> without contacting the provider.
    /// </summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Sends <paramref name="messages"/> to the model and returns its reply. Never throws for provider errors.
    /// </summary>
    /// <param name="messages">The conversation, starting with the system message.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The reply text, or a <c>ServiceUnavailable</c> failure when the service is not configured, the provider
    /// rejects the request or fails, the reply is empty or malformed, or the call times out.
    /// </returns>
    Task<Result<string>> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken);
}
