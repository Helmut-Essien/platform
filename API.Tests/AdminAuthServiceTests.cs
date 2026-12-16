using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Api.Configuration;
using Platform.Api.Data;
using Platform.Api.Identity;
using Platform.Api.Services;
using Platform.Api.Services.Email;
using Platform.Shared.Dtos.Auth;
using Platform.Shared.Enums;
using Xunit;

namespace API.Tests;

public class AdminAuthServiceTests
{
    [Fact]
    public async Task RequestPasswordResetAsync_DoesNotThrowForUnknownEmail()
    {
        await using var db = CreateDb();
        var service = CreateService(db);

        var exception = await Record.ExceptionAsync(() =>
            service.RequestPasswordResetAsync("missing@example.test"));

        Assert.Null(exception);
        Assert.Empty(db.EmailOutboxMessages);
    }

    [Fact]
    public async Task RequestPasswordResetAsync_QueuesEncryptedOutboxWithoutPlaintextToken()
    {
        await using var db = CreateDb();
        var userManager = CreateUserManager(db);
        await userManager.CreateAsync(new ApplicationUser
        {
            UserName = "admin@example.test",
            Email = "admin@example.test",
            EmailConfirmed = true
        }, "Password1!");

        var protector = CreateProtector();
        var service = CreateService(db, protector);
        await service.RequestPasswordResetAsync("admin@example.test");

        var message = Assert.Single(db.EmailOutboxMessages);
        Assert.Equal(EmailDeliveryKind.PasswordReset, message.Kind);
        Assert.Equal("admin@example.test", message.ToEmail);
        Assert.Contains(AdminAuthService.ResetLinkPlaceholder, message.HtmlBody);
        Assert.DoesNotContain("token=", message.HtmlBody);
        Assert.DoesNotContain("reset-password?", message.HtmlBody);
        Assert.NotNull(message.EncryptedPayload);

        var link = protector.Unprotect(message.EncryptedPayload!);
        Assert.Contains("reset-password?", link);
        Assert.Contains("token=", link);
        Assert.Contains("admin%40example.test", link);
    }

    [Fact]
    public async Task ResetPasswordAsync_ThrowsForInvalidToken()
    {
        await using var db = CreateDb();
        var userManager = CreateUserManager(db);
        await userManager.CreateAsync(new ApplicationUser
        {
            UserName = "admin@example.test",
            Email = "admin@example.test",
            EmailConfirmed = true
        }, "Password1!");

        var service = CreateService(db);

        var ex = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync("admin@example.test", "not-a-valid-token", "NewPassword1!"));
        Assert.Equal(AuthErrorCodes.ResetLinkInvalid, ex.Code);
    }

    [Fact]
    public async Task ResetPasswordAsync_UnknownEmail_LooksExactlyLikeABadLink()
    {
        await using var db = CreateDb();
        var (user, _) = await CreateUserAsync(db);
        var service = CreateService(db);

        var unknown = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync("nobody@example.test", "bm90LWEtdG9rZW4", "NewPassword2"));
        var badToken = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync(user.Email!, "bm90LWEtdG9rZW4", "NewPassword2"));
        var malformed = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync(user.Email!, "%%%not base64%%%", "NewPassword2"));

        Assert.All([unknown, badToken, malformed], e =>
        {
            Assert.Equal(AuthErrorCodes.ResetLinkInvalid, e.Code);
            Assert.Equal(PasswordResetException.InvalidLinkMessage, e.Message);
        });
    }

    [Fact]
    public async Task ResetPasswordAsync_LinkWorksOnce()
    {
        await using var db = CreateDb();
        var (user, userManager) = await CreateUserAsync(db);
        var encoded = await EncodedTokenAsync(userManager, user);
        var service = CreateService(db);

        await service.ResetPasswordAsync(user.Email!, encoded, "NewPassword2");
        var second = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync(user.Email!, encoded, "OtherPassword3"));

        Assert.Equal(AuthErrorCodes.ResetLinkInvalid, second.Code);
        Assert.True(await userManager.CheckPasswordAsync(user, "NewPassword2"));
    }

    [Fact]
    public async Task ResetPasswordAsync_WeakPassword_IsRejectedWithReadableReason_AndLinkStillWorks()
    {
        await using var db = CreateDb();
        var (user, userManager) = await CreateUserAsync(db);
        var encoded = await EncodedTokenAsync(userManager, user);
        var service = CreateService(db);

        var ex = await Assert.ThrowsAsync<PasswordResetException>(() =>
            service.ResetPasswordAsync(user.Email!, encoded, "short"));

        Assert.Equal(AuthErrorCodes.PasswordRejected, ex.Code);
        Assert.Contains("Passwords must be at least 8 characters", ex.Message);

        // A refused password does not burn the link.
        await service.ResetPasswordAsync(user.Email!, encoded, "NewPassword2");
        Assert.True(await userManager.CheckPasswordAsync(user, "NewPassword2"));
    }

    [Fact]
    public async Task ResetPasswordAsync_EmailIsTrimmedAndCaseInsensitive()
    {
        await using var db = CreateDb();
        var (user, userManager) = await CreateUserAsync(db);
        var encoded = await EncodedTokenAsync(userManager, user);

        await CreateService(db).ResetPasswordAsync("  ADMIN@Example.TEST ", encoded, "NewPassword2");

        Assert.True(await userManager.CheckPasswordAsync(user, "NewPassword2"));
    }

    [Fact]
    public async Task ResetPasswordAsync_EndsFailedSignInLockout()
    {
        await using var db = CreateDb();
        var (user, userManager) = await CreateUserAsync(db);
        for (var i = 0; i < userManager.Options.Lockout.MaxFailedAccessAttempts; i++)
            await userManager.AccessFailedAsync(user);
        Assert.True(await userManager.IsLockedOutAsync(user));

        await CreateService(db).ResetPasswordAsync(user.Email!, await EncodedTokenAsync(userManager, user), "NewPassword2");

        Assert.False(await userManager.IsLockedOutAsync(user));
        Assert.Equal(0, await userManager.GetAccessFailedCountAsync(user));
    }

    [Fact]
    public async Task ResetPasswordAsync_LeavesADeliberateLongLockoutAlone()
    {
        await using var db = CreateDb();
        var (user, userManager) = await CreateUserAsync(db);
        await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(1));

        await CreateService(db).ResetPasswordAsync(user.Email!, await EncodedTokenAsync(userManager, user), "NewPassword2");

        Assert.True(await userManager.IsLockedOutAsync(user));
    }

    [Fact]
    public async Task RequestPasswordResetAsync_RepeatWithinCooldown_QueuesOneEmail()
    {
        await using var db = CreateDb();
        var (user, _) = await CreateUserAsync(db);
        var service = CreateService(db);

        await service.RequestPasswordResetAsync(user.Email!);
        await service.RequestPasswordResetAsync(user.Email!);
        await service.RequestPasswordResetAsync(" ADMIN@EXAMPLE.TEST ");

        Assert.Single(db.EmailOutboxMessages);
    }

    [Fact]
    public async Task RequestPasswordResetAsync_AfterCooldown_QueuesAgain()
    {
        await using var db = CreateDb();
        var (user, _) = await CreateUserAsync(db);
        var service = CreateService(db);

        await service.RequestPasswordResetAsync(user.Email!);
        var first = Assert.Single(db.EmailOutboxMessages);
        first.CreatedAt = DateTime.UtcNow - AdminAuthService.ResendCooldown - TimeSpan.FromSeconds(1);
        await db.SaveChangesAsync();

        await service.RequestPasswordResetAsync(user.Email!);

        Assert.Equal(2, db.EmailOutboxMessages.Count());
    }

    [Fact]
    public async Task RequestPasswordResetAsync_OtherEmailKindsDoNotCountTowardsCooldown()
    {
        await using var db = CreateDb();
        var (user, _) = await CreateUserAsync(db);
        new EmailOutboxService(db).Enqueue(EmailDeliveryKind.LicenseKey, user.Email!, "Key", "<p>key</p>");
        await db.SaveChangesAsync();

        await CreateService(db).RequestPasswordResetAsync(user.Email!);

        Assert.Single(db.EmailOutboxMessages, m => m.Kind == EmailDeliveryKind.PasswordReset);
    }

    [Fact]
    public async Task RequestPasswordResetAsync_LinksAndSendsToTheAccountAddress_NotTheTypedOne()
    {
        await using var db = CreateDb();
        var userManager = CreateUserManager(db);
        await userManager.CreateAsync(new ApplicationUser
        {
            UserName = "Boss@Example.test",
            Email = "Boss@Example.test",
            EmailConfirmed = true
        }, "Password1!");
        var protector = CreateProtector();

        await CreateService(db, protector).RequestPasswordResetAsync("  boss@EXAMPLE.test  ");

        var message = Assert.Single(db.EmailOutboxMessages);
        Assert.Equal("boss@example.test", message.ToEmail);
        Assert.Contains("email=Boss%40Example.test&", protector.Unprotect(message.EncryptedPayload!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RequestPasswordResetAsync_BlankEmail_DoesNothing(string email)
    {
        await using var db = CreateDb();
        await CreateUserAsync(db);

        await CreateService(db).RequestPasswordResetAsync(email);

        Assert.Empty(db.EmailOutboxMessages);
    }

    [Fact]
    public async Task Postgres_RequestCooldownAndResetFlow()
    {
        await using var pg = await PostgresBehaviorTests.TempDatabase.CreateAsync();
        if (pg is null)
            return;

        await using var db = pg.NewContext();
        var (user, userManager) = await CreateUserAsync(db);
        var protector = CreateProtector();
        var service = CreateService(db, protector);

        await service.RequestPasswordResetAsync(" Admin@Example.TEST ");
        await service.RequestPasswordResetAsync("admin@example.test");
        await using (var check = pg.NewContext())
            Assert.Equal(1, await check.EmailOutboxMessages.CountAsync(m => m.Kind == EmailDeliveryKind.PasswordReset));

        for (var i = 0; i < userManager.Options.Lockout.MaxFailedAccessAttempts; i++)
            await userManager.AccessFailedAsync(user);

        var link = protector.Unprotect((await db.EmailOutboxMessages.SingleAsync()).EncryptedPayload!);
        var token = link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..];
        await service.ResetPasswordAsync(user.Email!, token, "NewPassword2");

        await using var after = pg.NewContext();
        var stored = await after.Users.SingleAsync(u => u.Id == user.Id);
        Assert.Null(stored.LockoutEnd);
        Assert.Equal(0, stored.AccessFailedCount);
        await Assert.ThrowsAsync<PasswordResetException>(() => service.ResetPasswordAsync(user.Email!, token, "OtherPassword3"));
    }

    private static async Task<(ApplicationUser User, UserManager<ApplicationUser> Manager)> CreateUserAsync(AppDbContext db)
    {
        var userManager = CreateUserManager(db);
        var user = new ApplicationUser
        {
            UserName = "admin@example.test",
            Email = "admin@example.test",
            EmailConfirmed = true,
            LockoutEnabled = true
        };
        var created = await userManager.CreateAsync(user, "Password1!");
        Assert.True(created.Succeeded);
        return (user, userManager);
    }

    private static async Task<string> EncodedTokenAsync(UserManager<ApplicationUser> userManager, ApplicationUser user) =>
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
            System.Text.Encoding.UTF8.GetBytes(await userManager.GeneratePasswordResetTokenAsync(user)));

    [Fact]
    public async Task ResetPasswordAsync_UpdatesPasswordWithValidToken()
    {
        await using var db = CreateDb();
        var userManager = CreateUserManager(db);
        var user = new ApplicationUser
        {
            UserName = "admin@example.test",
            Email = "admin@example.test",
            EmailConfirmed = true
        };
        await userManager.CreateAsync(user, "Password1!");
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var encoded = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
            System.Text.Encoding.UTF8.GetBytes(token));

        var service = CreateService(db);
        await service.ResetPasswordAsync(user.Email!, encoded, "NewPassword2!");

        Assert.True(await userManager.CheckPasswordAsync(user, "NewPassword2!"));
    }

    private static AdminAuthService CreateService(AppDbContext db, EmailPayloadProtector? protector = null)
    {
        var userManager = CreateUserManager(db);
        return new AdminAuthService(
            userManager,
            db,
            new EmailOutboxService(db),
            protector ?? CreateProtector(),
            new EmailTemplateService(),
            Options.Create(new AuthSettings { ClientBaseUrl = "http://localhost:5154" }),
            NullLogger<AdminAuthService>.Instance);
    }

    private static EmailPayloadProtector CreateProtector()
    {
        var settings = Options.Create(new EmailSettings
        {
            Outbox = new EmailOutboxSettings
            {
                EncryptionKey = "Platform_Test_Outbox_Encryption_Key_Min32!"
            }
        });
        var config = new ConfigurationBuilder().Build();
        return new EmailPayloadProtector(settings, config, new FakeHostEnvironment());
    }

    private static UserManager<ApplicationUser> CreateUserManager(AppDbContext db)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton(db);
        // Same password and lockout policy as production (AuthenticationExtensions).
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 8;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .Services
            .AddScoped<IUserStore<ApplicationUser>>(_ => new UserStore<ApplicationUser>(db));

        return services.BuildServiceProvider().GetRequiredService<UserManager<ApplicationUser>>();
    }

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(NUlid.Ulid.NewUlid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "API.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
