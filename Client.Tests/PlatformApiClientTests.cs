using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Client.Services;
using Platform.Shared.Dtos.Audit;
using Platform.Shared.Dtos.Auth;
using Platform.Shared.Dtos.Billing;
using Platform.Shared.Dtos.Common;
using Platform.Shared.Dtos.Customers;
using Platform.Shared.Dtos.Licenses;
using Platform.Shared.Dtos.ServiceProducts;
using Platform.Shared.Enums;
using Xunit;

namespace Client.Tests;

public class PlatformApiClientTests
{
    [Fact]
    public async Task GetInvoicesPagedAsync_SendsCustomerIdFilter()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new PagedResult<InvoiceDto> { Items = [], TotalCount = 0, Page = 1, PageSize = 25 }));
        var client = CreateClient(handler);

        await client.GetInvoicesPagedAsync("cust 1&x", page: 1, pageSize: 25);

        Assert.Contains("customerId=cust%201%26x", handler.LastRequest!.RequestUri!.Query);
    }

    [Fact]
    public async Task LookupInvoiceAsync_404_IsNotFound()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await client.LookupInvoiceAsync("missing");

        Assert.True(result.NotFound);
        Assert.False(result.IsError);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task LookupInvoiceAsync_OtherFailures_AreErrors(HttpStatusCode status)
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ => new HttpResponseMessage(status)));

        var result = await client.LookupInvoiceAsync("inv1");

        Assert.True(result.IsError);
        Assert.False(result.NotFound);
    }

    [Fact]
    public async Task LookupInvoiceAsync_NetworkFailure_IsError()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ => throw new HttpRequestException("down")));

        var result = await client.LookupInvoiceAsync("inv1");

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task PagedLists_AppendSortQuery_OnlyWhenSortRequested()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new PagedResult<CustomerDto> { Items = [], TotalCount = 0, Page = 1, PageSize = 25 }));
        var client = CreateClient(handler);

        await client.GetCustomersPagedAsync(1, 25, sortBy: "name", sortDesc: true);
        var query = handler.LastRequest!.RequestUri!.Query;
        Assert.Contains("sortBy=name", query);
        Assert.Contains("sortDesc=true", query);

        await client.GetCustomersPagedAsync(1, 25, sortBy: "created");
        query = handler.LastRequest!.RequestUri!.Query;
        Assert.Contains("sortBy=created", query);
        Assert.DoesNotContain("sortDesc", query);

        await client.GetCustomersPagedAsync(1, 25);
        Assert.DoesNotContain("sortBy", handler.LastRequest!.RequestUri!.Query);
    }

    [Fact]
    public async Task ValidateLicenseAsync_SendsIntegrationKeyHeaderAndPayload()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new ValidateLicenseResponse
            {
                IsValid = true,
                PlanName = "Growth"
            }));
        var client = CreateClient(handler);

        var result = await client.ValidateLicenseAsync("pk_hostel_secret", new ValidateLicenseRequest
        {
            LicenseKey = "HOSTEL-ABCD-1234",
            ServiceCode = "HOSTEL"
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("/api/licenses/validate", handler.LastRequest!.RequestUri!.PathAndQuery);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.True(handler.LastRequest.Headers.TryGetValues("X-Integration-Key", out var values));
        Assert.Equal("pk_hostel_secret", Assert.Single(values));

        var body = JsonSerializer.Deserialize<ValidateLicenseRequest>(
            handler.LastRequestBody!,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("HOSTEL-ABCD-1234", body!.LicenseKey);
        Assert.Equal("HOSTEL", body.ServiceCode);
    }

    [Fact]
    public async Task GetAuditLogsPagedAsync_SendsServerSideFilters()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new PagedResult<AuditLogDto> { Items = [], TotalCount = 0, Page = 2, PageSize = 50 }));
        var client = CreateClient(handler);

        await client.GetAuditLogsPagedAsync(
            page: 2, pageSize: 50, customerId: "c1", action: AuditAction.InvoiceVoided, search: " a&b ");

        var query = handler.LastRequest!.RequestUri!.PathAndQuery;
        Assert.StartsWith("/api/audit-logs/paged?", query);
        Assert.Contains("page=2", query);
        Assert.Contains("pageSize=50", query);
        Assert.Contains("customerId=c1", query);
        Assert.Contains("action=InvoiceVoided", query);
        Assert.Contains("search=a%26b", query);
    }

    [Fact]
    public async Task GetInvoicesPagedAsync_SendsServerSideFilters()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new PagedResult<InvoiceDto> { Items = [], TotalCount = 0, Page = 1, PageSize = 25 }));
        var client = CreateClient(handler);

        await client.GetInvoicesPagedAsync(
            status: InvoiceStatus.Overdue,
            search: " Acme & Co ",
            issuedFrom: new DateTime(2026, 3, 1),
            issuedTo: new DateTime(2026, 3, 31));

        var query = handler.LastRequest!.RequestUri!.PathAndQuery;
        Assert.Contains("status=Overdue", query);
        Assert.Contains("search=Acme%20%26%20Co", query);
        Assert.Contains("issuedFrom=2026-03-01", query);
        Assert.Contains("issuedTo=2026-03-31", query);
    }

    [Fact]
    public async Task ReadAllPagesAsync_WalksEveryPageUsingTheApiPageSizeCap()
    {
        var requested = new List<(int Page, int Size)>();
        var all = Enumerable.Range(1, 230).ToList();

        var result = await PlatformApiClient.ReadAllPagesAsync<int>((page, size) =>
        {
            requested.Add((page, size));
            return Task.FromResult(new PagedResult<int>
            {
                Items = all.Skip((page - 1) * size).Take(size).ToList(),
                TotalCount = all.Count,
                Page = page,
                PageSize = size
            });
        });

        Assert.Equal(all, result);
        Assert.Equal([(1, 100), (2, 100), (3, 100)], requested);
    }

    [Fact]
    public async Task ForgotPasswordAsync_PostsToForgotPasswordEndpoint()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new { message = "If an account exists for that email, a reset link has been sent." }));
        var client = CreateClient(handler);

        var result = await client.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "admin@test.com" });

        Assert.True(result.IsSuccess);
        Assert.Equal("/api/auth/forgot-password", handler.LastRequest!.RequestUri!.PathAndQuery);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
    }

    [Fact]
    public async Task ResetPasswordAsync_PostsToResetPasswordEndpoint()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new { message = "Password has been reset. You can sign in with your new password." }));
        var client = CreateClient(handler);

        var result = await client.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = "admin@test.com",
            Token = "token-value",
            NewPassword = "NewPassword1!"
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("/api/auth/reset-password", handler.LastRequest!.RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task ResetPasswordAsync_Failure_CarriesStatusAndErrorCode()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ => JsonResponse(
            new { message = "This reset link is invalid.", code = AuthErrorCodes.ResetLinkInvalid, status = 400 },
            HttpStatusCode.BadRequest)));

        var result = await client.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = "admin@test.com",
            Token = "t",
            NewPassword = "NewPassword1"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(AuthErrorCodes.ResetLinkInvalid, result.ErrorCode);
        Assert.Equal("This reset link is invalid.", result.ErrorMessage);
    }

    [Fact]
    public async Task ForgotPasswordAsync_NonJsonFailure_StillCarriesStatus()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("<html>slow down</html>") }));

        var result = await client.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "admin@test.com" });

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpStatusCode.TooManyRequests, result.StatusCode);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public async Task GetLicensesPagedAsync_EscapesCustomerIdInQueryString()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new PagedResult<LicenseDto>
            {
                Items = [],
                TotalCount = 0,
                Page = 2,
                PageSize = 10
            }));
        var client = CreateClient(handler);

        await client.GetLicensesPagedAsync("customer/id with spaces", page: 2, pageSize: 10);

        Assert.Equal(
            "/api/licenses?page=2&pageSize=10&customerId=customer%2Fid%20with%20spaces",
            handler.LastRequest!.RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task CreateInvoiceAsync_PostsInvoiceRequestAndReadsResponse()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(new InvoiceDto
            {
                Id = "invoice-1",
                CustomerId = "customer-1",
                InvoiceNumber = "INV-2026-00001",
                Status = InvoiceStatus.Sent,
                IssueDate = DateTime.UtcNow,
                Currency = "USD",
                TotalAmount = 125m,
                AmountDue = 125m,
                Receipts = []
            }));
        var client = CreateClient(handler);

        var result = await client.CreateInvoiceAsync(new CreateInvoiceRequest
        {
            CustomerId = "customer-1",
            Status = InvoiceStatus.Sent,
            Currency = "usd",
            Subtotal = 100m,
            TaxAmount = 25m
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("INV-2026-00001", result.Data!.InvoiceNumber);
        Assert.Equal("/api/invoices", handler.LastRequest!.RequestUri!.PathAndQuery);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);

        var body = await handler.LastRequest.Content!.ReadFromJsonAsync<CreateInvoiceRequest>();
        Assert.Equal("customer-1", body!.CustomerId);
        Assert.Equal(100m, body.Subtotal);
        Assert.Equal(25m, body.TaxAmount);
    }

    [Fact]
    public async Task CreateCustomerAsync_ParsesValidationErrors()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse(
                new
                {
                    message = "Validation failed.",
                    errors = new Dictionary<string, string[]>
                    {
                        ["ContactEmail"] = ["Enter a valid email address"]
                    }
                },
                HttpStatusCode.BadRequest));
        var client = CreateClient(handler);

        var result = await client.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Acme",
            ContactEmail = "invalid"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal("Validation failed.", result.ErrorMessage);
        Assert.Equal("Enter a valid email address", result.FieldErrors!["ContactEmail"][0]);
    }

    [Fact]
    public async Task GetCustomersPagedAsync_ReturnsEmptyPageWhenJsonBodyIsNull()
    {
        var handler = new CapturingHttpMessageHandler(_ =>
            JsonResponse<PagedResult<CustomerDto>?>(null));
        var client = CreateClient(handler);

        var result = await client.GetCustomersPagedAsync(page: 3, pageSize: 15);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
        Assert.Equal(3, result.Page);
        Assert.Equal(15, result.PageSize);
    }

    [Fact]
    public async Task GetOnlinePaymentsStatusAsync_IsCachedUntilInvalidated()
    {
        var calls = 0;
        var handler = new CapturingHttpMessageHandler(_ =>
        {
            calls++;
            return JsonResponse(new Platform.Shared.Dtos.Payments.OnlinePaymentsStatusDto { Enabled = true });
        });
        var client = CreateClient(handler);

        Assert.True((await client.GetOnlinePaymentsStatusAsync())!.Enabled);
        await client.GetOnlinePaymentsStatusAsync();
        Assert.Equal(1, calls);

        client.InvalidateOnlinePaymentsStatus();
        await client.GetOnlinePaymentsStatusAsync();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task GetCheckoutStatusAsync_NetworkFailure_IsQuietFailure()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ => throw new HttpRequestException("down")));

        var result = await client.GetCheckoutStatusAsync("INV 1", "PLT-1");

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task LicenseDevices_ListAndRelease_UseExpectedRoutes()
    {
        var handler = new CapturingHttpMessageHandler(req => req.Method == HttpMethod.Get
            ? JsonResponse(new List<LicenseDeviceDto> { new() { Id = "d1", Fingerprint = "abc" } })
            : JsonResponse(new LicenseDeviceDto { Id = "d1", Fingerprint = "abc", RevokedAt = DateTime.UtcNow }));
        var client = CreateClient(handler);

        var devices = await client.GetLicenseDevicesAsync("lic 1");
        Assert.Single(devices);
        Assert.EndsWith("api/licenses/lic%201/devices", handler.LastRequest!.RequestUri!.AbsolutePath);

        var released = await client.ReleaseLicenseDeviceAsync("lic1", "d1");
        Assert.True(released.IsSuccess);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.EndsWith("api/licenses/lic1/devices/d1/release", handler.LastRequest.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task ProductPlans_CrudUsageAndRemap_UseExpectedRoutes()
    {
        var plan = new ProductPlanDto { Id = "pl1", ServiceProductId = "prod 1", Code = "workshop", DisplayName = "Workshop", IsActive = true };
        var handler = new CapturingHttpMessageHandler(req => req.RequestUri!.AbsolutePath.EndsWith("/plans/usage")
            ? JsonResponse(new List<ProductPlanUsageDto> { new() { PlanName = "Pro", LicenseCount = 2, RemappableCount = 2 } })
            : req.RequestUri.AbsolutePath.EndsWith("/plans/remap")
                ? JsonResponse(new RemapProductPlanResultDto { FromPlanName = "Pro", ToCode = "workshop", UpdatedCount = 2 })
                : req.Method == HttpMethod.Delete ? new HttpResponseMessage(HttpStatusCode.NoContent) : JsonResponse(plan));
        var client = CreateClient(handler);

        var created = await client.CreateProductPlanAsync("prod 1", new CreateProductPlanRequest { Code = "workshop", DisplayName = "Workshop" });
        Assert.True(created.IsSuccess);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.EndsWith("api/serviceproducts/prod%201/plans", handler.LastRequest.RequestUri!.AbsolutePath);

        var updated = await client.UpdateProductPlanAsync("prod 1", "pl1", new UpdateProductPlanRequest { DisplayName = "W", IsActive = false });
        Assert.True(updated.IsSuccess);
        Assert.Equal(HttpMethod.Put, handler.LastRequest!.Method);
        Assert.EndsWith("api/serviceproducts/prod%201/plans/pl1", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.Contains("\"isActive\":false", handler.LastRequestBody);

        var usage = await client.GetProductPlanUsageAsync("prod 1");
        Assert.Equal("Pro", usage.Data!.Single().PlanName);
        Assert.EndsWith("api/serviceproducts/prod%201/plans/usage", handler.LastRequest!.RequestUri!.AbsolutePath);

        var remap = await client.RemapProductPlanAsync("prod 1", new RemapProductPlanRequest { FromPlanName = "Pro", ToCode = "workshop", DryRun = true });
        Assert.Equal(2, remap.Data!.UpdatedCount);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Contains("\"dryRun\":true", handler.LastRequestBody);

        var (ok, _) = await client.DeleteProductPlanAsync("prod 1", "pl1");
        Assert.True(ok);
        Assert.Equal(HttpMethod.Delete, handler.LastRequest!.Method);
    }

    [Fact]
    public async Task DeleteProductPlanAsync_Conflict_SurfacesTheServerMessage()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ =>
            JsonResponse(new { message = "Licenses are on the 'workshop' plan." }, HttpStatusCode.BadRequest)));

        var (ok, error) = await client.DeleteProductPlanAsync("p", "pl");

        Assert.False(ok);
        Assert.Contains("workshop", error);
    }

    [Fact]
    public void ServiceProductDto_DeserializesWithPlansAndDefault_AndWithoutThem()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var withPlans = JsonSerializer.Deserialize<ServiceProductDto>(
            """{"id":"p","name":"N","code":"C","defaultMaxDevices":1,"plans":[{"id":"1","serviceProductId":"p","code":"starter","displayName":"Starter","sortOrder":1,"isActive":true}]}""", web)!;
        Assert.Equal(1, withPlans.DefaultMaxDevices);
        Assert.Equal("starter", Assert.Single(withPlans.Plans).Code);

        var old = JsonSerializer.Deserialize<ServiceProductDto>("""{"id":"p","name":"N","code":"C"}""", web)!;
        Assert.Null(old.DefaultMaxDevices);
        Assert.Empty(old.Plans);
    }

    [Fact]
    public void LicenseDto_DeserializesPlanDisplayName_AndAnOlderAnswerWithoutIt()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var withName = JsonSerializer.Deserialize<LicenseDto>(
            """{"id":"l","customerId":"c","serviceProductId":"p","planName":"workshop","planDisplayName":"Workshop"}""", web)!;
        Assert.Equal(("workshop", "Workshop"), (withName.PlanName, withName.PlanDisplayName));

        // An older API answer has no display name: the screens fall back to the stored name.
        var old = JsonSerializer.Deserialize<LicenseDto>(
            """{"id":"l","customerId":"c","serviceProductId":"p","planName":"Pro"}""", web)!;
        Assert.Null(old.PlanDisplayName);
        Assert.Equal("Pro", old.PlanDisplayName ?? old.PlanName);
    }

    [Fact]
    public async Task ReleaseAllLicenseDevicesAsync_PostsToReleaseAll_AndReadsTheCount()
    {
        var handler = new CapturingHttpMessageHandler(_ => JsonResponse(new ReleaseAllDevicesResultDto { ReleasedCount = 3 }));
        var client = CreateClient(handler);

        var result = await client.ReleaseAllLicenseDevicesAsync("lic 1");

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Data!.ReleasedCount);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.EndsWith("api/licenses/lic%201/devices/release-all", handler.LastRequest.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task ReleaseAllLicenseDevicesAsync_NotFound_SurfacesTheMessage()
    {
        var client = CreateClient(new CapturingHttpMessageHandler(_ =>
            JsonResponse(new { message = "License not found." }, HttpStatusCode.NotFound)));

        var result = await client.ReleaseAllLicenseDevicesAsync("x");

        Assert.False(result.IsSuccess);
        Assert.Contains("License not found", result.ErrorMessage);
    }

    [Fact]
    public async Task PriceChangeCalls_UseTheirRoutes_AndEscapeIds()
    {
        var handler = new CapturingHttpMessageHandler(req => req.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/preview") => JsonResponse(new PlanPriceChangePreviewDto { PlanCode = "workshop", PlanDisplayName = "Workshop", NewCurrency = "GHS" }),
            var p when p.EndsWith("/price-change") => JsonResponse(new SchedulePlanPriceChangeResultDto { ScheduledCount = 2 }),
            var p when p.EndsWith("/cancel") => JsonResponse(new LicensePriceChangeDto { Id = "c1", LicenseId = "l 1", PlanCode = "workshop", NewCurrency = "GHS" }),
            _ => JsonResponse(new List<LicensePriceChangeDto>())
        });
        var client = CreateClient(handler);
        var change = new PlanPriceChangeRequest { Amount = 700m, Currency = "GHS", EffectiveFrom = new DateTime(2027, 3, 1) };

        Assert.True((await client.PreviewPlanPriceChangeAsync("p 1", "plan/1", change)).IsSuccess);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.EndsWith("api/serviceproducts/p%201/plans/plan%2F1/price-change/preview", handler.LastRequest.RequestUri!.AbsoluteUri);

        var scheduled = await client.SchedulePlanPriceChangeAsync("p 1", "plan/1", new SchedulePlanPriceChangeRequest { Amount = 700m, LicenseIds = ["l1"] });
        Assert.Equal(2, scheduled.Data!.ScheduledCount);
        Assert.EndsWith("api/serviceproducts/p%201/plans/plan%2F1/price-change", handler.LastRequest.RequestUri!.AbsoluteUri);

        Assert.True((await client.GetLicensePriceChangesAsync("l 1")).IsSuccess);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.EndsWith("api/licenses/l%201/price-changes", handler.LastRequest.RequestUri!.AbsoluteUri);

        Assert.Equal("c1", (await client.CancelLicensePriceChangeAsync("l 1", "c/1")).Data!.Id);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.EndsWith("api/licenses/l%201/price-changes/c%2F1/cancel", handler.LastRequest.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public void PriceText_FormatsPricesForTheAdminScreens()
    {
        Assert.Equal("No price", Platform.Client.Helpers.PriceText.Format(null, 0, "GHS", 12));
        Assert.Equal("—", Platform.Client.Helpers.PriceText.Format(null));
        Assert.Equal("GHS 600.00 + GHS 90.00 tax / year", Platform.Client.Helpers.PriceText.Format(
            new PlanPriceDto { Amount = 600m, TaxAmount = 90m, Currency = "GHS", PeriodMonths = 12 }));
        Assert.Equal("USD 50.00 / 6 months", Platform.Client.Helpers.PriceText.Format(50m, 0, "USD", 6));
    }

    private static PlatformApiClient CreateClient(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://platform.test/")
        };

        return new PlatformApiClient(http, new ApiFailureNotifier());
    }

    private static HttpResponseMessage JsonResponse<T>(T value, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = JsonContent.Create(value, options: new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
    }

    private sealed class CapturingHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return responder(request);
        }
    }
}
