using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Platform.Api.Configuration;
using Platform.Api.Controllers;
using Platform.Api.Extensions;
using Platform.Api.Services;
using Platform.Shared.Dtos.Auth;
using Xunit;

namespace API.Tests;

/// <summary>The HTTP contract the forgot/reset pages rely on.</summary>
public class PasswordResetEndpointTests
{
    [Fact]
    public async Task ResetPassword_InvalidLink_Returns400WithStableCode()
    {
        var controller = CreateController(new FakeAdminAuth { ResetThrows = PasswordResetException.InvalidLink() });

        var result = await controller.ResetPassword(Request(), CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var body = JsonSerializer.SerializeToElement(bad.Value);
        Assert.Equal(AuthErrorCodes.ResetLinkInvalid, body.GetProperty("code").GetString());
        Assert.Equal(PasswordResetException.InvalidLinkMessage, body.GetProperty("message").GetString());
        Assert.Equal(400, body.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task ResetPassword_PasswordRejected_Returns400WithReason()
    {
        var controller = CreateController(new FakeAdminAuth
        {
            ResetThrows = new PasswordResetException(AuthErrorCodes.PasswordRejected, "Passwords must have at least one digit ('0'-'9').")
        });

        var result = await controller.ResetPassword(Request(), CancellationToken.None);

        var body = JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal(AuthErrorCodes.PasswordRejected, body.GetProperty("code").GetString());
        Assert.Contains("digit", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ResetPassword_OtherFailures_AreLeftToTheGlobalHandler()
    {
        var controller = CreateController(new FakeAdminAuth { ResetThrows = new InvalidOperationException("boom") });

        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.ResetPassword(Request(), CancellationToken.None));
    }

    [Fact]
    public async Task ForgotPassword_AlwaysAnswersTheSameGenericMessage()
    {
        var auth = new FakeAdminAuth();
        var controller = CreateController(auth);

        var result = await controller.ForgotPassword(new ForgotPasswordRequest { Email = "who@example.test" }, CancellationToken.None);

        var body = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal("If an account exists for that email, a reset link has been sent.", body.GetProperty("message").GetString());
        Assert.Equal("who@example.test", auth.RequestedEmail);
    }

    [Theory]
    [InlineData(nameof(AuthController.ForgotPassword), RateLimitingExtensions.AuthPasswordResetPolicy)]
    [InlineData(nameof(AuthController.ResetPassword), RateLimitingExtensions.AuthPasswordResetPolicy)]
    [InlineData(nameof(AuthController.Login), RateLimitingExtensions.AuthLoginPolicy)]
    public void ResetEndpoints_HaveTheirOwnRateLimitBucket_SeparateFromSignIn(string action, string policy)
    {
        var attribute = typeof(AuthController).GetMethod(action)!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.Equal(policy, attribute?.PolicyName);
    }

    [Fact]
    public void CommittedAppSettings_RateLimiting_BindsWithNoUnknownKeys()
    {
        var repoRoot = AppContext.BaseDirectory;
        while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot, "Platform.slnx")))
            repoRoot = Path.GetDirectoryName(repoRoot);
        Assert.NotNull(repoRoot);

        var section = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(repoRoot!, "API", "appsettings.json"), optional: false)
            .Build()
            .GetSection(RateLimitingSettings.SectionName);
        var settings = section.Get<RateLimitingSettings>(o => o.ErrorOnUnknownConfiguration = true)!;

        Assert.True(settings.AuthPasswordResetPermitLimit > 0);
        Assert.True(settings.AuthPasswordResetWindowMinutes > 0);
    }

    [Fact]
    public void ResetRequest_RejectsOversizedPasswordAndToken()
    {
        var ok = Request();
        Assert.True(IsValid(ok));

        var longPassword = Request();
        longPassword.NewPassword = "Aa1" + new string('x', AuthLimits.PasswordMaxLength);
        Assert.False(IsValid(longPassword));

        var longToken = Request();
        longToken.Token = new string('t', AuthLimits.ResetTokenMaxLength + 1);
        Assert.False(IsValid(longToken));

        var atLimit = Request();
        atLimit.NewPassword = "Aa1" + new string('x', AuthLimits.PasswordMaxLength - 3);
        Assert.True(IsValid(atLimit));
    }

    private static bool IsValid(object model) =>
        Validator.TryValidateObject(model, new ValidationContext(model), [], validateAllProperties: true);

    private static ResetPasswordRequest Request() => new()
    {
        Email = "admin@example.test",
        Token = "dG9rZW4",
        NewPassword = "NewPassword2"
    };

    private static AuthController CreateController(IAdminAuthService auth) =>
        new(userManager: null!, signInManager: null!, jwtTokenService: null!, adminAuth: auth);

    private sealed class FakeAdminAuth : IAdminAuthService
    {
        public Exception? ResetThrows { get; init; }

        public string? RequestedEmail { get; private set; }

        public Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
        {
            RequestedEmail = email;
            return Task.CompletedTask;
        }

        public Task ResetPasswordAsync(string email, string token, string newPassword, CancellationToken cancellationToken = default) =>
            ResetThrows is null ? Task.CompletedTask : Task.FromException(ResetThrows);
    }
}
