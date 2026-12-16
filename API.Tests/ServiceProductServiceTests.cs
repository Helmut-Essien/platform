using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Api.Configuration;
using Platform.Api.Data;
using Platform.Api.Entities;
using Platform.Api.Services;
using Platform.Api.Services.Licensing;
using Platform.Shared.Dtos.Audit;
using Platform.Shared.Dtos.ServiceProducts;
using Platform.Shared.Enums;
using Xunit;

namespace API.Tests;

public class ServiceProductServiceTests
{
    [Fact]
    public async Task DeleteAsync_DeletesProductWhenNoLicensesExist()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var auditLog = new FakeAuditLogService();
        var service = new ServiceProductService(db, auditLog);

        await service.DeleteAsync(product.Id, performedBy: "admin@example.com");

        Assert.False(await db.ServiceProducts.AnyAsync(p => p.Id == product.Id));
        Assert.Contains(auditLog.Entries, e =>
            e.Action == AuditAction.ServiceProductDeleted &&
            e.DetailsJson!.Contains(product.Id));
    }

    [Fact]
    public async Task DeleteAsync_ThrowsWhenProductNotFound()
    {
        await using var db = CreateDbContext();
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            service.DeleteAsync("nonexistent-id", performedBy: "admin@example.com"));

        Assert.Equal("Service product not found.", ex.Message);
    }

    [Fact]
    public async Task DeleteAsync_ThrowsWhenProductHasLicenses()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var customer = new Customer
        {
            Name = "Acme Ltd",
            ContactEmail = "billing@acme.test"
        };
        var license = new License
        {
            Customer = customer,
            CustomerId = customer.Id,
            ServiceProduct = product,
            ServiceProductId = product.Id,
            Status = LicenseStatus.Active,
            PlanName = "Pro",
            LicenseKeyHash = "hash-placeholder"
        };
        db.AddRange(customer, license);
        await db.SaveChangesAsync();

        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteAsync(product.Id, performedBy: "admin@example.com"));

        Assert.Equal("Cannot delete a service product that has licenses.", ex.Message);
    }

    [Fact]
    public async Task DeleteAsync_ThrowsWhenProductHasInvoices()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var customer = new Customer
        {
            Name = "Acme Ltd",
            ContactEmail = "billing@acme.test"
        };
        var invoice = new Invoice
        {
            Customer = customer,
            CustomerId = customer.Id,
            ServiceProduct = product,
            ServiceProductId = product.Id,
            InvoiceNumber = "INV-2026-00001",
            Currency = "USD",
            Status = InvoiceStatus.Sent
        };
        db.AddRange(customer, invoice);
        await db.SaveChangesAsync();

        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteAsync(product.Id, performedBy: "admin@example.com"));

        Assert.Equal("Cannot delete a service product that has associated invoices.", ex.Message);
    }

    [Fact]
    public async Task DeleteAsync_ThrowsWhenProductHasActiveIntegrationKey()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var key = new IntegrationKey
        {
            ServiceProduct = product,
            ServiceProductId = product.Id,
            KeyHash = BCrypt.Net.BCrypt.HashPassword("secret-abc"),
            IsActive = true
        };
        db.IntegrationKeys.Add(key);
        await db.SaveChangesAsync();

        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteAsync(product.Id, performedBy: "admin@example.com"));

        Assert.Equal("Cannot delete a service product that has active integration keys.", ex.Message);
    }

    [Fact]
    public async Task DeleteAsync_AllowsDeletionWhenAllKeysAreRevoked()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var key = new IntegrationKey
        {
            ServiceProduct = product,
            ServiceProductId = product.Id,
            KeyHash = BCrypt.Net.BCrypt.HashPassword("secret-abc"),
            IsActive = false
        };
        db.IntegrationKeys.Add(key);
        await db.SaveChangesAsync();

        var auditLog = new FakeAuditLogService();
        var service = new ServiceProductService(db, auditLog);

        await service.DeleteAsync(product.Id, performedBy: "admin@example.com");

        Assert.False(await db.ServiceProducts.AnyAsync(p => p.Id == product.Id));
        Assert.False(await db.IntegrationKeys.AnyAsync(k => k.Id == key.Id));
        Assert.Contains(auditLog.Entries, e =>
            e.Action == AuditAction.ServiceProductDeleted);
    }

    [Fact]
    public async Task UpdateAsync_ChangesCode_WhenUnique()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var auditLog = new FakeAuditLogService();
        var service = new ServiceProductService(db, auditLog);

        var updated = await service.UpdateAsync(product.Id, new UpdateServiceProductRequest
        {
            Name = product.Name,
            Code = " new01 ",
            IsAvailableForSale = product.IsAvailableForSale
        }, performedBy: "admin@example.com");

        Assert.Equal("NEW01", updated.Code);
        Assert.Equal("NEW01", (await db.ServiceProducts.FindAsync(product.Id))!.Code);
        Assert.Contains(auditLog.Entries, e =>
            e.Action == AuditAction.ServiceProductUpdated &&
            e.DetailsJson!.Contains("\"code\":\"NEW01\"") &&
            e.DetailsJson.Contains("\"previousCode\":\"TEST01\""));
    }

    [Fact]
    public async Task UpdateAsync_ThrowsWhenCodeBelongsToAnotherProduct()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        db.ServiceProducts.Add(new ServiceProduct { Name = "Other Product", Code = "OTHER" });
        await db.SaveChangesAsync();

        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(product.Id, new UpdateServiceProductRequest
            {
                Name = product.Name,
                Code = "other"
            }, performedBy: "admin@example.com"));

        Assert.Equal("Service product code 'OTHER' already exists.", ex.Message);

        db.ChangeTracker.Clear();
        Assert.Equal("TEST01", (await db.ServiceProducts.AsNoTracking().SingleAsync(p => p.Id == product.Id)).Code);
    }

    [Fact]
    public async Task UpdateAsync_LeavesCodeUnchanged_WhenNotProvided()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var updated = await service.UpdateAsync(product.Id, new UpdateServiceProductRequest
        {
            Name = "Renamed",
            Code = "   "
        }, performedBy: "admin@example.com");

        Assert.Equal("TEST01", updated.Code);
        Assert.Equal("Renamed", updated.Name);
    }

    [Fact]
    public async Task UpdateAsync_InvalidatesIntegrationKeyCache_WhenCodeChanges()
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var cache = new IntegrationKeyCache(Options.Create(new LicensingSettings { IntegrationKeyCacheSeconds = 60 }));
        var service = new ServiceProductService(db, new FakeAuditLogService(), cache);

        var cacheKey = IntegrationKeyCache.KeyOf("lookup-hash", null);
        cache.Set(cacheKey,
            new IntegrationKeyCache.Entry("key-id", product.Id, product.Code, lastUsedAt: null),
            cache.Generation);
        Assert.True(cache.TryGet(cacheKey, out var cached));
        Assert.Equal("TEST01", cached.ServiceProductCode);

        await service.UpdateAsync(product.Id, new UpdateServiceProductRequest
        {
            Name = product.Name,
            Code = "NEW01"
        }, performedBy: "admin@example.com");

        Assert.False(cache.TryGet(cacheKey, out _));
    }

    [Theory]
    [InlineData("HOSTEL2")]
    [InlineData("HOSTEL_2")]
    [InlineData("hostel-2")]
    [InlineData(" hostel ")]
    public async Task CreateAsync_AcceptsAllowedCodeCharacters(string code)
    {
        await using var db = CreateDbContext();
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var created = await service.CreateAsync(
            new CreateServiceProductRequest { Name = "Svc", Code = code }, performedBy: "admin@example.com");

        Assert.Matches("^[A-Z0-9][A-Z0-9_-]*$", created.Code);
    }

    [Theory]
    [InlineData("HOSTEL 2")]
    [InlineData("HOSTEL.2")]
    [InlineData("HOSTEL/2")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_RejectsInvalidCodeCharacters(string code)
    {
        await using var db = CreateDbContext();
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(new CreateServiceProductRequest { Name = "Svc", Code = code }, performedBy: "admin@example.com"));

        Assert.Equal("Code can only contain letters, digits, hyphens and underscores.", ex.Message);
        Assert.False(await db.ServiceProducts.AnyAsync());
    }

    [Theory]
    [InlineData("BAD CODE")]
    [InlineData("BAD.CODE")]
    public async Task UpdateAsync_RejectsInvalidCodeCharacters(string code)
    {
        await using var db = CreateDbContext();
        var product = await SeedServiceProductAsync(db);
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(product.Id, new UpdateServiceProductRequest
            {
                Name = product.Name,
                Code = code
            }, performedBy: "admin@example.com"));

        Assert.Equal("Code can only contain letters, digits, hyphens and underscores.", ex.Message);
    }

    [Fact]
    public async Task UpdateAsync_AllowsUnchangedLegacyCode_WithDisallowedCharacters()
    {
        await using var db = CreateDbContext();
        var product = new ServiceProduct { Name = "Legacy", Code = "LEGACY.CODE" };
        db.ServiceProducts.Add(product);
        await db.SaveChangesAsync();
        var service = new ServiceProductService(db, new FakeAuditLogService());

        var updated = await service.UpdateAsync(product.Id, new UpdateServiceProductRequest
        {
            Name = "Renamed",
            Code = "LEGACY.CODE"
        }, performedBy: "admin@example.com");

        Assert.Equal("LEGACY.CODE", updated.Code);
        Assert.Equal("Renamed", updated.Name);
    }

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(NUlid.Ulid.NewUlid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static async Task<ServiceProduct> SeedServiceProductAsync(AppDbContext db)
    {
        var product = new ServiceProduct
        {
            Name = "Test Product",
            Code = "TEST01"
        };

        db.ServiceProducts.Add(product);
        await db.SaveChangesAsync();
        return product;
    }

    private sealed class FakeAuditLogService : IAuditLogService
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<IReadOnlyList<AuditLogDto>> ListAsync(
            string? customerId = null,
            string? licenseId = null,
            AuditAction? action = null,
            int limit = 100,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<AuditLogDto>>([]);
        }

        public Task WriteAsync(
            AuditAction action,
            string performedBy,
            string? customerId = null,
            string? licenseId = null,
            string? invoiceId = null,
            string? detailsJson = null,
            string? ipAddress = null,
            CancellationToken cancellationToken = default)
        {
            Entries.Add(new AuditEntry(action, performedBy, customerId, licenseId, invoiceId, detailsJson, ipAddress));
            return Task.CompletedTask;
        }
    }

    private sealed record AuditEntry(
        AuditAction Action,
        string PerformedBy,
        string? CustomerId,
        string? LicenseId,
        string? InvoiceId,
        string? DetailsJson,
        string? IpAddress);
}
