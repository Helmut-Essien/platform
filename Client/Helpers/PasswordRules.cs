using Platform.Shared.Dtos.Auth;

namespace Platform.Client.Helpers;

public sealed record PasswordRuleResult(string Label, bool Met);

public enum PasswordStrength
{
    None,
    Weak,
    Fair,
    Good,
    Strong
}

/// <summary>
/// The admin password policy as the API enforces it (Identity options in AuthenticationExtensions), so the
/// reset page can show the rules up front and tick them off while typing. Identity counts only ASCII A-Z,
/// a-z and 0-9 for the character rules, so these checks do too (an "É" does not satisfy "uppercase").
/// </summary>
public static class PasswordRules
{
    public static IReadOnlyList<PasswordRuleResult> Evaluate(string? password)
    {
        var pw = password ?? "";
        return
        [
            new($"At least {AuthLimits.PasswordMinLength} characters", pw.Length >= AuthLimits.PasswordMinLength),
            new("An uppercase letter (A-Z)", pw.Any(IsAsciiUpper)),
            new("A lowercase letter (a-z)", pw.Any(IsAsciiLower)),
            new("A number (0-9)", pw.Any(char.IsAsciiDigit))
        ];
    }

    public static bool IsTooLong(string? password) => (password?.Length ?? 0) > AuthLimits.PasswordMaxLength;

    public static bool MeetsPolicy(string? password) =>
        !IsTooLong(password) && Evaluate(password).All(r => r.Met);

    /// <summary>The first unmet rule as a sentence, or null when the password is acceptable.</summary>
    public static string? FirstProblem(string? password)
    {
        var pw = password ?? "";
        if (pw.Length == 0)
            return "Enter a new password.";
        if (IsTooLong(pw))
            return $"Use at most {AuthLimits.PasswordMaxLength} characters.";
        if (pw.Length < AuthLimits.PasswordMinLength)
            return $"Use at least {AuthLimits.PasswordMinLength} characters.";
        if (!pw.Any(IsAsciiUpper))
            return "Add an uppercase letter (A-Z).";
        if (!pw.Any(IsAsciiLower))
            return "Add a lowercase letter (a-z).";
        if (!pw.Any(char.IsAsciiDigit))
            return "Add a number (0-9).";
        return null;
    }

    private static readonly string[] CommonFragments =
        ["password", "passw0rd", "123456", "qwerty", "letmein", "welcome", "admin", "helmutcode", "abc123"];

    /// <summary>
    /// A rough guide only (the policy is the gate): length is what matters most, then variety. Passwords that
    /// meet the policy but are built on a well-known fragment or one repeated character stay at Fair.
    /// </summary>
    public static PasswordStrength Strength(string? password)
    {
        var pw = password ?? "";
        if (pw.Length == 0)
            return PasswordStrength.None;
        if (!MeetsPolicy(pw))
            return PasswordStrength.Weak;

        var lower = pw.ToLowerInvariant();
        if (CommonFragments.Any(lower.Contains) || pw.Distinct().Count() < 5)
            return PasswordStrength.Fair;

        var points = 0;
        if (pw.Length >= 12) points++;
        if (pw.Length >= 16) points++;
        if (pw.Any(c => !char.IsAsciiLetterOrDigit(c))) points++;

        return points switch
        {
            0 => PasswordStrength.Fair,
            1 => PasswordStrength.Good,
            _ => PasswordStrength.Strong
        };
    }

    public static string Describe(PasswordStrength strength) => strength switch
    {
        PasswordStrength.Weak => "Too weak",
        PasswordStrength.Fair => "Fair",
        PasswordStrength.Good => "Good",
        PasswordStrength.Strong => "Strong",
        _ => ""
    };

    private static bool IsAsciiUpper(char c) => c is >= 'A' and <= 'Z';

    private static bool IsAsciiLower(char c) => c is >= 'a' and <= 'z';
}
