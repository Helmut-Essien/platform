using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Api.Configuration;
using Platform.Api.Data;
using Platform.Api.Identity;
using Platform.Api.Services.Email;
using Platform.Shared.Dtos.Auth;
using Platform.Shared.Enums;

namespace Platform.Api.Services;

public class AdminAuthService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    IEmailOutboxService outbox,
    EmailPayloadProtector protector,
    EmailTemplateService templates,
    IOptions<AuthSettings> authSettings,
    ILogger<AdminAuthService> logger) : IAdminAuthService
{
    public const string ResetLinkPlaceholder = "{{RESET_LINK}}";

    /// <summary>One reset email per account per window, however many requests arrive (inbox flooding, double clicks).</summary>
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

    public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        var lookupEmail = (email ?? "").Trim();
        if (lookupEmail.Length == 0)
            return;

        var user = await userManager.FindByEmailAsync(lookupEmail);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            logger.LogDebug("Password reset requested for unknown email");
            return;
        }

        // Send to, and link with, the address on the account, not whatever casing or spacing was typed.
        var accountEmail = user.Email;
        var outboxRecipient = accountEmail.Trim().ToLowerInvariant(); // the outbox stores recipients this way
        var cutoff = DateTime.UtcNow - ResendCooldown;
        var sentRecently = await db.EmailOutboxMessages.AnyAsync(
            m => m.Kind == EmailDeliveryKind.PasswordReset && m.ToEmail == outboxRecipient && m.CreatedAt > cutoff,
            cancellationToken);
        if (sentRecently)
        {
            logger.LogInformation("Password reset for {Email} skipped: one was queued in the last {Seconds} s",
                accountEmail, (int)ResendCooldown.TotalSeconds);
            return;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var baseUrl = authSettings.Value.ClientBaseUrl.TrimEnd('/');
        var resetLink =
            $"{baseUrl}/reset-password?email={Uri.EscapeDataString(accountEmail)}&token={encodedToken}";

        var template = templates.PasswordReset(accountEmail, ResetLinkPlaceholder);
        outbox.Enqueue(
            EmailDeliveryKind.PasswordReset,
            accountEmail,
            template.Subject,
            template.Html,
            encryptedPayload: protector.Protect(resetLink));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Password reset email queued for {Email}", accountEmail);
    }

    public async Task ResetPasswordAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        // Unknown account, malformed token and expired/used token all get the same answer, so a guessed
        // email with a junk token cannot tell whether the account exists.
        var lookupEmail = (email ?? "").Trim();
        if (lookupEmail.Length == 0 || string.IsNullOrWhiteSpace(token))
            throw PasswordResetException.InvalidLink();

        var user = await userManager.FindByEmailAsync(lookupEmail);
        if (user is null)
            throw PasswordResetException.InvalidLink();

        string decodedToken;
        try
        {
            decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token.Trim()));
        }
        catch (FormatException)
        {
            throw PasswordResetException.InvalidLink();
        }

        var result = await userManager.ResetPasswordAsync(user, decodedToken, newPassword);
        if (!result.Succeeded)
        {
            var errors = result.Errors.ToList();
            if (errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
                throw PasswordResetException.InvalidLink();

            var passwordErrors = errors
                .Where(e => e.Code.StartsWith("Password", StringComparison.Ordinal))
                .Select(e => e.Description)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .ToList();
            if (passwordErrors.Count > 0)
                throw new PasswordResetException(AuthErrorCodes.PasswordRejected, string.Join(" ", passwordErrors));

            logger.LogWarning("Password reset for {Email} failed: {Codes}",
                user.Email, string.Join(",", errors.Select(e => e.Code)));
            throw new InvalidOperationException("Password reset failed. Please try again.");
        }

        await ClearFailedSignInLockoutAsync(user);
        logger.LogInformation("Password reset completed for {Email}", user.Email);
    }

    /// <summary>
    /// Proving control of the inbox ends a lockout caused by failed sign-ins, otherwise the new password
    /// would be refused as "Invalid email or password" for up to the lockout window. A lockout longer than
    /// the failed-sign-in window was set on purpose and is left alone.
    /// </summary>
    private async Task ClearFailedSignInLockoutAsync(ApplicationUser user)
    {
        try
        {
            var lockoutEnd = await userManager.GetLockoutEndDateAsync(user);
            var failedSignInWindow = userManager.Options.Lockout.DefaultLockoutTimeSpan;
            if (lockoutEnd is { } end && end > DateTimeOffset.UtcNow
                && end <= DateTimeOffset.UtcNow + failedSignInWindow + TimeSpan.FromMinutes(1))
                await userManager.SetLockoutEndDateAsync(user, null);

            if (await userManager.GetAccessFailedCountAsync(user) > 0)
                await userManager.ResetAccessFailedCountAsync(user);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The password is already changed; a stale lockout only delays sign-in, so do not fail the reset.
            logger.LogWarning(ex, "Could not clear sign-in lockout after password reset for {Email}", user.Email);
        }
    }
}
