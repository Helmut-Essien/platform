using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Platform.Client.Helpers;
using Platform.Client.Pages;
using Platform.Client.Services;
using Platform.Shared.Dtos.Auth;
using Xunit;

namespace Client.Tests;

/// <summary>Rendered behaviour of the forgot-password and reset-password pages.</summary>
public class PasswordResetPagesTests : TestContext
{
    private readonly ScriptedHandler _api = new();

    public PasswordResetPagesTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(new PlatformApiClient(
            new HttpClient(_api) { BaseAddress = new Uri("https://platform.test/") },
            new ApiFailureNotifier()));
    }

    // ------------------------------------------------------------------ forgot password

    [Fact]
    public void Forgot_ShowsHeadingAndEmailFieldWithAutocomplete()
    {
        var cut = RenderComponent<ForgotPassword>();

        Assert.Equal("Forgot your password?", cut.Find("h1").TextContent.Trim());
        var input = cut.Find("#forgot-email");
        Assert.Equal("email", input.GetAttribute("autocomplete"));
        Assert.Equal("email", input.GetAttribute("type"));
    }

    [Fact]
    public void Forgot_PrefillsEmailFromQuery()
    {
        NavigateTo("/forgot-password?email=boss%40example.com");

        var cut = RenderComponent<ForgotPassword>();

        Assert.Equal("boss@example.com", cut.Find("#forgot-email").GetAttribute("value"));
    }

    [Fact]
    public void Forgot_InvalidEmail_ShowsFieldError_AndSendsNothing()
    {
        var cut = RenderComponent<ForgotPassword>();

        cut.Find("#forgot-email").Input("not-an-email");
        cut.Find("form").Submit();

        Assert.Contains(AuthFlowText.InvalidEmail, cut.Markup);
        Assert.Equal(0, _api.Calls);
    }

    [Fact]
    public void Forgot_DoubleSubmit_SendsOneRequest_ThenShowsGenericConfirmationWithCooldown()
    {
        var gate = _api.Hold(HttpStatusCode.OK, new { message = "ok" });
        var cut = RenderComponent<ForgotPassword>();

        cut.Find("#forgot-email").Input("  admin@example.com ");
        cut.Find("form").Submit();
        cut.Find("form").Submit();
        Assert.True(cut.Find("button[type=submit]").HasAttribute("disabled"));
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.Equal("Check your email", cut.Find("h1").TextContent.Trim()));
        Assert.Equal(1, _api.Calls);
        Assert.Contains("\"email\":\"admin@example.com\"", _api.LastBody);
        Assert.Contains("If an admin account uses", cut.Markup);
        Assert.Contains("admin@example.com", cut.Find(".auth-email").TextContent);
        var resend = cut.FindAll("button").First(b => b.TextContent.Contains("Resend"));
        Assert.True(resend.HasAttribute("disabled"));
        Assert.Matches(@"Resend link in 0:[0-5]\d|Resend link in 1:00", resend.TextContent.Trim());
        Assert.Equal("/login?email=admin%40example.com", cut.Find("a.auth-back-link").GetAttribute("href"));
    }

    [Fact]
    public void Forgot_UseDifferentEmail_ReturnsToForm_AndSameAddressStaysInCooldown()
    {
        _api.Respond(HttpStatusCode.OK, new { message = "ok" });
        var cut = RenderComponent<ForgotPassword>();
        cut.Find("#forgot-email").Input("admin@example.com");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal("Check your email", cut.Find("h1").TextContent.Trim()));

        cut.FindAll("button").First(b => b.TextContent.Contains("Use a different email")).Click();

        Assert.Equal("admin@example.com", cut.Find("#forgot-email").GetAttribute("value"));
        Assert.Contains("Send again in", cut.Find("button[type=submit]").TextContent);
        cut.Find("#forgot-email").Input("other@example.com");
        Assert.Contains("Send reset link", cut.Find("button[type=submit]").TextContent);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, AuthFlowText.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError, AuthFlowText.ForgotGeneric)]
    public void Forgot_ServerFailure_ShowsFriendlyTextInLiveRegion(HttpStatusCode status, string expected)
    {
        _api.Respond(status, new { message = "Npgsql.PostgresException: boom" });
        var cut = RenderComponent<ForgotPassword>();

        cut.Find("#forgot-email").Input("admin@example.com");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("Npgsql", cut.Markup);
        Assert.Equal("Forgot your password?", cut.Find("h1").TextContent.Trim());
    }

    // ------------------------------------------------------------------ reset password

    [Theory]
    [InlineData("/reset-password")]
    [InlineData("/reset-password?email=admin%40example.com")]
    [InlineData("/reset-password?token=abc")]
    [InlineData("/reset-password?email=not-an-email&token=abc")]
    public void Reset_IncompleteLink_ShowsWayToRequestANewOne(string url)
    {
        NavigateTo(url);

        var cut = RenderComponent<ResetPassword>();

        Assert.Equal("This reset link can't be used", cut.Find("h1").TextContent.Trim());
        Assert.Contains("The link is incomplete.", cut.Markup);
        Assert.Empty(cut.FindAll("input[type=password]"));
        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href")?.StartsWith("/forgot-password") == true);
    }

    [Fact]
    public void Reset_Form_ShowsAccount_RulesUpFront_AndPasswordManagerHints()
    {
        NavigateTo(ValidLink);

        var cut = RenderComponent<ResetPassword>();

        Assert.Equal("Choose a new password", cut.Find("h1").TextContent.Trim());
        Assert.Contains("admin@example.com", cut.Find(".auth-email").TextContent);
        Assert.Equal("username", cut.Find("input[name=username]").GetAttribute("autocomplete"));
        Assert.Equal("new-password", cut.Find("#reset-new-password").GetAttribute("autocomplete"));
        Assert.Equal("new-password", cut.Find("#reset-confirm-password").GetAttribute("autocomplete"));
        Assert.Equal(4, cut.FindAll(".pw-rule").Count);
        Assert.Empty(cut.FindAll(".pw-rule--met"));

        cut.Find("#reset-new-password").Input("abcdefgh");

        Assert.Equal(2, cut.FindAll(".pw-rule--met").Count); // length + lowercase
        Assert.Contains("Strength:", cut.Find(".pw-meter").TextContent);
    }

    [Fact]
    public void Reset_ShowHideToggle_SwitchesBothFields()
    {
        NavigateTo(ValidLink);
        var cut = RenderComponent<ResetPassword>();

        cut.Find("button[aria-label='Show passwords']").Click();

        Assert.Equal("text", cut.Find("#reset-new-password").GetAttribute("type"));
        Assert.Equal("text", cut.Find("#reset-confirm-password").GetAttribute("type"));
        Assert.NotNull(cut.Find("button[aria-label='Hide passwords']"));
    }

    [Fact]
    public void Reset_Mismatch_OrWeakPassword_DoesNotCallTheServer()
    {
        NavigateTo(ValidLink);
        var cut = RenderComponent<ResetPassword>();

        cut.Find("#reset-new-password").Input("NewPassword2");
        cut.Find("#reset-confirm-password").Input("NewPassword3");
        cut.Find("form").Submit();
        Assert.Contains("Passwords don't match.", cut.Find("form").TextContent);

        cut.Find("#reset-new-password").Input("weak");
        cut.Find("#reset-confirm-password").Input("weak");
        cut.Find("form").Submit();
        Assert.Contains("Use at least 8 characters.", cut.Find("form").TextContent);

        Assert.Equal(0, _api.Calls);
    }

    [Fact]
    public void Reset_Success_DoubleSubmitSendsOnce_ThenOffersSignInWithEmail()
    {
        NavigateTo(ValidLink);
        var gate = _api.Hold(HttpStatusCode.OK, new { message = "ok" });
        var cut = RenderComponent<ResetPassword>();

        FillValid(cut);
        cut.Find("form").Submit();
        cut.Find("form").Submit();
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.Equal("Password updated", cut.Find("h1").TextContent.Trim()));
        Assert.Equal(1, _api.Calls);
        using var body = JsonDocument.Parse(_api.LastBody!);
        Assert.Equal("admin@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal("tok_EN-123", body.RootElement.GetProperty("token").GetString());
        Assert.Equal("NewPassword2", body.RootElement.GetProperty("newPassword").GetString());
        Assert.Empty(cut.FindAll("input[type=password]"));
        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "/login?email=admin%40example.com");
    }

    [Fact]
    public void Reset_ExpiredOrUsedLink_SwitchesToRequestNewLink()
    {
        NavigateTo(ValidLink);
        _api.Respond(HttpStatusCode.BadRequest, new { message = "Invalid token.", code = AuthErrorCodes.ResetLinkInvalid });
        var cut = RenderComponent<ResetPassword>();

        FillValid(cut);
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Equal("This reset link can't be used", cut.Find("h1").TextContent.Trim()));
        Assert.Contains("expired or already been used", cut.Markup);
        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "/forgot-password?email=admin%40example.com");
        Assert.DoesNotContain("Invalid token.", cut.Markup);
    }

    [Fact]
    public void Reset_PasswordRejected_StaysOnForm_WithReason()
    {
        NavigateTo(ValidLink);
        _api.Respond(HttpStatusCode.BadRequest, new
        {
            message = "Passwords must have at least one non alphanumeric character.",
            code = AuthErrorCodes.PasswordRejected
        });
        var cut = RenderComponent<ResetPassword>();

        FillValid(cut);
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains("non alphanumeric", cut.Find("[role=alert]").TextContent));
        Assert.Equal("Choose a new password", cut.Find("h1").TextContent.Trim());
        Assert.False(cut.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public void Reset_ServerError_ShowsFriendlyText_NotRawText()
    {
        NavigateTo(ValidLink);
        _api.Respond(HttpStatusCode.InternalServerError, new { message = "System.NullReferenceException at ..." });
        var cut = RenderComponent<ResetPassword>();

        FillValid(cut);
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains(AuthFlowText.ResetGeneric, cut.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("NullReference", cut.Markup);
    }

    private const string ValidLink = "/reset-password?email=admin%40example.com&token=tok_EN-123";

    private static void FillValid(IRenderedComponent<ResetPassword> cut)
    {
        cut.Find("#reset-new-password").Input("NewPassword2");
        cut.Find("#reset-confirm-password").Input("NewPassword2");
    }

    private void NavigateTo(string url) => Services.GetRequiredService<FakeNavigationManager>().NavigateTo(url);

    /// <summary>Answers API calls with a scripted response; can hold the answer to test double submits.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private object _body = new { message = "ok" };
        private TaskCompletionSource? _gate;

        public int Calls { get; private set; }

        public string? LastBody { get; private set; }

        public void Respond(HttpStatusCode status, object body)
        {
            _status = status;
            _body = body;
        }

        public TaskCompletionSource Hold(HttpStatusCode status, object body)
        {
            Respond(status, body);
            _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _gate;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (_gate is not null)
                await _gate.Task;
            return new HttpResponseMessage(_status)
            {
                Content = JsonContent.Create(_body, options: new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
        }
    }
}
