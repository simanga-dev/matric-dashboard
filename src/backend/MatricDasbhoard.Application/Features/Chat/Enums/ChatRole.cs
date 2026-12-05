namespace MatricDasbhoard.Application.Features.Chat.Enums;

/// <summary>
/// The author of a chat completion message.
/// </summary>
public enum ChatRole
{
    /// <summary>Instructions that set the model's behaviour.</summary>
    System = 0,

    /// <summary>Content supplied on behalf of the end user.</summary>
    User = 1,

    /// <summary>A previous model reply.</summary>
    Assistant = 2
}
