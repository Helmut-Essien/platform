namespace Platform.Shared.Dtos.Auth;

/// <summary>Stable machine-readable codes in auth error bodies (<c>code</c>), so the UI never has to match on message text.</summary>
public static class AuthErrorCodes
{
    /// <summary>The reset link is unknown, malformed, expired or already used. The fix is always a new link.</summary>
    public const string ResetLinkInvalid = "reset_link_invalid";

    /// <summary>The link is fine but the new password breaks the password policy.</summary>
    public const string PasswordRejected = "password_rejected";
}
