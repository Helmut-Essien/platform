using Platform.Shared.Dtos.Auth;

namespace Platform.Api.Services;

/// <summary>
/// A reset that cannot go through. <see cref="Code"/> is one of <see cref="AuthErrorCodes"/>; the message is safe to show.
/// Derives from <see cref="InvalidOperationException"/> so the global handler still answers 400 if it escapes.
/// </summary>
public sealed class PasswordResetException(string code, string message) : InvalidOperationException(message)
{
    public const string InvalidLinkMessage =
        "This reset link is invalid, has expired or was already used. Request a new one.";

    public string Code { get; } = code;

    public static PasswordResetException InvalidLink() => new(AuthErrorCodes.ResetLinkInvalid, InvalidLinkMessage);
}
