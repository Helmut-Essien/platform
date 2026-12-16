namespace Platform.Shared.Dtos.Auth;

/// <summary>Shared by the API (validation) and the client (input maxlength and the rules checklist).</summary>
public static class AuthLimits
{
    public const int EmailMaxLength = 256;

    /// <summary>Matches the Identity policy in the API's AuthenticationExtensions.</summary>
    public const int PasswordMinLength = 8;

    /// <summary>Upper bound so a huge body cannot make the server hash megabytes; long passphrases still fit.</summary>
    public const int PasswordMaxLength = 128;

    /// <summary>Encoded Identity reset tokens are a few hundred characters; this is a generous ceiling.</summary>
    public const int ResetTokenMaxLength = 2048;
}
