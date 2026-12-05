using MatricDasbhoard.Application.Features.Chat.Enums;

namespace MatricDasbhoard.Application.Features.Chat.Dtos;

/// <summary>
/// One message sent to a chat completion model.
/// </summary>
/// <param name="Role">Who authored the message.</param>
/// <param name="Content">The message text.</param>
public sealed record ChatMessage(ChatRole Role, string Content);
