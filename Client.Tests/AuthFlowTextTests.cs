using System.Net;
using Platform.Client.Helpers;
using Platform.Client.Services;
using Platform.Shared.Dtos.Auth;
using Xunit;

namespace Client.Tests;

public class AuthFlowTextTests
{
    [Theory]
    [InlineData("admin@example.com", true)]
    [InlineData("  admin@example.com  ", true)]
    [InlineData("admin@localhost", true)]
    [InlineData("a+b@x.co", true)]
    [InlineData("admin", false)]
    [InlineData("@example.com", false)]
    [InlineData("admin@", false)]
    [InlineData("a@b@c.com", false)]
    [InlineData("ad min@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LooksLikeEmail(string? value, bool expected) => Assert.Equal(expected, AuthFlowText.LooksLikeEmail(value));

    [Fact]
    public void LooksLikeEmail_RejectsOverlongAddresses() =>
        Assert.False(AuthFlowText.LooksLikeEmail(new string('a', AuthLimits.EmailMaxLength) + "@x.com"));

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, AuthFlowText.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable, NetworkFailureHandler.UnreachableMessage)]
    [InlineData(HttpStatusCode.BadRequest, AuthFlowText.InvalidEmail)]
    [InlineData(HttpStatusCode.InternalServerError, AuthFlowText.ForgotGeneric)]
    public void ForgotFailure_NeverShowsRawServerText(HttpStatusCode status, string expected)
    {
        var result = Fail("Npgsql.PostgresException: 53300 too many connections", status);
        Assert.Equal(expected, AuthFlowText.ForgotFailure(result));
    }

    [Fact]
    public void ResetFailure_InvalidLinkCode_MeansNewLink()
    {
        var (kind, _) = AuthFlowText.ResetFailure(Fail("whatever", HttpStatusCode.BadRequest, code: AuthErrorCodes.ResetLinkInvalid));
        Assert.Equal(ResetFailureKind.InvalidLink, kind);
    }

    [Fact]
    public void ResetFailure_PasswordRejected_ShowsTheServerReason()
    {
        var (kind, message) = AuthFlowText.ResetFailure(Fail("Passwords must have at least one digit ('0'-'9').",
            HttpStatusCode.BadRequest, code: AuthErrorCodes.PasswordRejected));
        Assert.Equal(ResetFailureKind.PasswordRejected, kind);
        Assert.Contains("digit", message);
    }

    [Fact]
    public void ResetFailure_ModelValidationOnPassword_IsAPasswordProblem_OnLinkFields_IsABrokenLink()
    {
        var pw = AuthFlowText.ResetFailure(Fail("x", HttpStatusCode.BadRequest,
            errors: new Dictionary<string, string[]> { ["NewPassword"] = ["Password must be at most 128 characters"] }));
        Assert.Equal((ResetFailureKind.PasswordRejected, "Password must be at most 128 characters"), pw);

        var token = AuthFlowText.ResetFailure(Fail("x", HttpStatusCode.BadRequest,
            errors: new Dictionary<string, string[]> { ["Token"] = ["Reset token is too long"] }));
        Assert.Equal(ResetFailureKind.InvalidLink, token.Kind);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, AuthFlowText.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable, NetworkFailureHandler.UnreachableMessage)]
    [InlineData(HttpStatusCode.InternalServerError, AuthFlowText.ResetGeneric)]
    [InlineData(HttpStatusCode.BadRequest, AuthFlowText.ResetGeneric)] // 400 with no code and no field errors
    public void ResetFailure_OtherwiseRetryWithFriendlyText(HttpStatusCode status, string expected)
    {
        var (kind, message) = AuthFlowText.ResetFailure(Fail("System.InvalidOperationException: stack...", status));
        Assert.Equal(ResetFailureKind.Retry, kind);
        Assert.Equal(expected, message);
    }

    private static ApiResult<object> Fail(
        string message,
        HttpStatusCode status,
        string? code = null,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ApiResult<object>.Fail(message, errors) with { StatusCode = status, ErrorCode = code };
}
