using Platform.Client.Helpers;
using Platform.Shared.Dtos.Auth;
using Xunit;

namespace Client.Tests;

public class PasswordRulesTests
{
    [Theory]
    [InlineData("Password1", true)]
    [InlineData("password1", false)] // no uppercase
    [InlineData("PASSWORD1", false)] // no lowercase
    [InlineData("Password", false)] // no digit
    [InlineData("Pass1", false)] // too short
    [InlineData("", false)]
    public void MeetsPolicy_MirrorsTheServerPolicy(string password, bool expected) =>
        Assert.Equal(expected, PasswordRules.MeetsPolicy(password));

    [Fact]
    public void NonAsciiLetters_DoNotCountAsUpperOrLower_LikeIdentity()
    {
        // Identity only counts A-Z / a-z / 0-9, so "É" and "é" must not tick the boxes.
        Assert.False(PasswordRules.MeetsPolicy("ÉÉÉÉééé1"));
        Assert.Equal("Add an uppercase letter (A-Z).", PasswordRules.FirstProblem("éééééééé1"));
        Assert.False(PasswordRules.MeetsPolicy("Password١")); // Arabic-Indic digit
    }

    [Fact]
    public void TooLong_IsRejected_ButTheLimitItselfIsFine()
    {
        var atLimit = "Aa1" + new string('x', AuthLimits.PasswordMaxLength - 3);
        Assert.True(PasswordRules.MeetsPolicy(atLimit));
        Assert.False(PasswordRules.MeetsPolicy(atLimit + "x"));
        Assert.StartsWith("Use at most", PasswordRules.FirstProblem(atLimit + "x"));
    }

    [Fact]
    public void Evaluate_ReportsEachRule()
    {
        var rules = PasswordRules.Evaluate("abc");
        Assert.Equal(4, rules.Count);
        Assert.Equal([false, false, true, false], rules.Select(r => r.Met).ToArray());
        Assert.All(PasswordRules.Evaluate(null), r => Assert.False(r.Met));
    }

    [Theory]
    [InlineData("", PasswordStrength.None)]
    [InlineData("abc", PasswordStrength.Weak)]
    [InlineData("Password1", PasswordStrength.Fair)] // common word
    [InlineData("Aaaaaaa1", PasswordStrength.Fair)] // little variety
    [InlineData("Sunrise2026", PasswordStrength.Fair)]
    [InlineData("Sunrise2026Ab", PasswordStrength.Good)]
    [InlineData("Sunrise-2026-Kumasi", PasswordStrength.Strong)]
    public void Strength_IsARoughGuide(string password, PasswordStrength expected) =>
        Assert.Equal(expected, PasswordRules.Strength(password));
}
