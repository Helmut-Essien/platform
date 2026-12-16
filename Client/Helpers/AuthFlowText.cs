using System.Net;
using Platform.Client.Services;
using Platform.Shared.Dtos.Auth;

namespace Platform.Client.Helpers;

public enum ResetFailureKind
{
    /// <summary>Unknown, malformed, expired or used link: the only fix is a new link.</summary>
    InvalidLink,

    /// <summary>The server refused the new password; the message says why and is safe to show.</summary>
    PasswordRejected,

    /// <summary>Anything else (offline, rate limited, server error): the user can simply try again.</summary>
    Retry
}

/// <summary>
/// Turns API failures on the forgot/reset pages into short, friendly text. Raw server text is shown only where
/// the server wrote it for people (password policy messages, the "cannot reach the server" message).
/// </summary>
public static class AuthFlowText
{
    public const string TooManyRequests = "Too many attempts from this device. Wait a few minutes, then try again.";

    public const string ForgotGeneric = "We couldn't send the reset link just now. Please try again in a moment.";

    public const string ResetGeneric = "We couldn't update your password just now. Please try again in a moment.";

    public const string InvalidEmail = "Enter a valid email address, like name@example.com.";

    /// <summary>Loose on purpose, like the API's [EmailAddress]: one '@' with something either side, no spaces.</summary>
    public static bool LooksLikeEmail(string? value)
    {
        var email = value?.Trim() ?? "";
        if (email.Length is 0 or > AuthLimits.EmailMaxLength || email.Any(char.IsWhiteSpace))
            return false;
        var at = email.IndexOf('@');
        return at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1;
    }

    public static string ForgotFailure(ApiResult<object> result) => result.StatusCode switch
    {
        HttpStatusCode.TooManyRequests => TooManyRequests,
        HttpStatusCode.ServiceUnavailable => NetworkFailureHandler.UnreachableMessage,
        HttpStatusCode.BadRequest => InvalidEmail,
        _ => ForgotGeneric
    };

    public static (ResetFailureKind Kind, string Message) ResetFailure(ApiResult<object> result)
    {
        if (string.Equals(result.ErrorCode, AuthErrorCodes.ResetLinkInvalid, StringComparison.Ordinal))
            return (ResetFailureKind.InvalidLink, "");

        if (string.Equals(result.ErrorCode, AuthErrorCodes.PasswordRejected, StringComparison.Ordinal))
            return (ResetFailureKind.PasswordRejected,
                string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Choose a different password." : result.ErrorMessage);

        switch (result.StatusCode)
        {
            case HttpStatusCode.TooManyRequests:
                return (ResetFailureKind.Retry, TooManyRequests);
            case HttpStatusCode.ServiceUnavailable:
                return (ResetFailureKind.Retry, NetworkFailureHandler.UnreachableMessage);
            case HttpStatusCode.BadRequest when result.FieldErrors is { Count: > 0 } errors:
                // Model validation (before the service runs): a password problem is the user's to fix;
                // a bad email or token in the link means the link itself is broken.
                var passwordError = errors
                    .Where(e => e.Key.Contains("password", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(e => e.Value)
                    .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
                return passwordError is not null
                    ? (ResetFailureKind.PasswordRejected, passwordError)
                    : (ResetFailureKind.InvalidLink, "");
            default:
                return (ResetFailureKind.Retry, ResetGeneric);
        }
    }
}
