using Platform.Shared.Dtos.Payments;
using System.Net.Http.Json;
using Platform.Shared.Dtos.Audit;
using Platform.Shared.Dtos.Auth;
using Platform.Shared.Dtos.Billing;
using Platform.Shared.Dtos.Common;
using Platform.Shared.Dtos.Customers;
using Platform.Shared.Dtos.Dashboard;
using Platform.Shared.Dtos.Email;
using Platform.Shared.Dtos.IntegrationKeys;
using Platform.Shared.Dtos.Licenses;
using Platform.Shared.Dtos.ServiceProducts;
using Platform.Shared.Dtos.Settings;
using Platform.Shared.Enums;

namespace Platform.Client.Services;

// Single public constructor on purpose: the typed-HttpClient factory (ActivatorUtilities) throws
// MultipleCtorsFound when a second public constructor is also satisfiable, which crashed every page.
public class PlatformApiClient(HttpClient http, ApiFailureNotifier notifier)
{

    /// <summary>
    /// GET + deserialize that never throws for transport, server or JSON failures: it reports the failure to the
    /// UI shell and returns <c>default</c> so list pages show an empty state rather than an unhandled error.
    /// Caller cancellation still propagates.
    /// </summary>
    private async Task<T?> GetJsonAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            return await http.GetFromJsonAsync<T>(url, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            // 401 is handled by ApiErrorHandler (redirect to login); do not add noise on top of it.
            if (ex.StatusCode != System.Net.HttpStatusCode.Unauthorized)
                notifier.Report(ex.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                    ? NetworkFailureHandler.UnreachableMessage
                    : "The server could not complete the request. Please try again.");
            return default;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or OperationCanceledException)
        {
            notifier.Report("The server returned an unexpected response. Please try again.");
            return default;
        }
    }

    public async Task<ApiResult<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/auth/login", request, ct);
        return await ToApiResultAsync<LoginResponse>(response, ct);
    }

    public async Task<ApiResult<object>> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/auth/forgot-password", request, ct);
        return await ToApiResultAsync<object>(response, ct);
    }

    public async Task<ApiResult<object>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/auth/reset-password", request, ct);
        return await ToApiResultAsync<object>(response, ct);
    }

    public async Task<LoginResponse?> GetMeAsync(CancellationToken ct = default) =>
        await GetJsonAsync<LoginResponse>("api/auth/me", ct);

    public async Task<DashboardStatsDto?> GetDashboardStatsAsync(CancellationToken ct = default) =>
        await GetJsonAsync<DashboardStatsDto>("api/dashboard/stats", ct);

    public async Task<PagedResult<CustomerDto>> GetCustomersPagedAsync(
        int page = 1,
        int pageSize = 25,
        string? search = null,
        string? status = null,
        string? created = null,
        string? sortBy = null,
        bool sortDesc = false,
        CancellationToken ct = default)
    {
        var url = $"api/customers?page={page}&pageSize={pageSize}";
        url += SortQuery(sortBy, sortDesc);
        if (!string.IsNullOrWhiteSpace(search))
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        if (!string.IsNullOrWhiteSpace(status) && status != "all")
            url += $"&status={Uri.EscapeDataString(status)}";
        if (!string.IsNullOrWhiteSpace(created) && created != "all")
            url += $"&created={Uri.EscapeDataString(created)}";

        return await GetJsonAsync<PagedResult<CustomerDto>>(url, ct)
            ?? new PagedResult<CustomerDto> { Items = [], TotalCount = 0, Page = page, PageSize = pageSize };
    }

    public async Task<CustomerDto?> GetCustomerAsync(string id, CancellationToken ct = default) =>
        await GetJsonAsync<CustomerDto>($"api/customers/{id}", ct);

    public async Task<ApiResult<CustomerDto>> CreateCustomerAsync(
        CreateCustomerRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/customers", request, ct);
        return await ToApiResultAsync<CustomerDto>(response, ct);
    }

    public async Task<ApiResult<CustomerDto>> UpdateCustomerAsync(
        string id,
        UpdateCustomerRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync($"api/customers/{id}", request, ct);
        return await ToApiResultAsync<CustomerDto>(response, ct);
    }

    public async Task<ApiResult<CustomerDto>> SuspendCustomerAsync(string id, string? reason = null, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/customers/{id}/suspend", new SuspendCustomerRequest { Reason = reason }, ct);
        return await ToApiResultAsync<CustomerDto>(response, ct);
    }

    public async Task<ApiResult<CustomerDto>> ReactivateCustomerAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/customers/{id}/reactivate", null, ct);
        return await ToApiResultAsync<CustomerDto>(response, ct);
    }

    public async Task<List<ServiceProductDto>> GetServiceProductsAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<ServiceProductDto>>("api/serviceproducts", ct) ?? [];

    public async Task<ApiResult<ServiceProductDto>> CreateServiceProductAsync(
        CreateServiceProductRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/serviceproducts", request, ct);
        return await ToApiResultAsync<ServiceProductDto>(response, ct);
    }

    public async Task<ApiResult<ServiceProductDto>> UpdateServiceProductAsync(
        string id,
        UpdateServiceProductRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync($"api/serviceproducts/{id}", request, ct);
        return await ToApiResultAsync<ServiceProductDto>(response, ct);
    }

    public async Task<(bool Success, string? ErrorMessage)> DeleteServiceProductAsync(string id, CancellationToken ct = default)
    {
        var response = await http.DeleteAsync($"api/serviceproducts/{id}", ct);
        if (response.IsSuccessStatusCode)
            return (true, null);

        var errorMessage = await GetErrorMessageAsync(response, ct);
        return (false, errorMessage ?? "Failed to delete service product.");
    }

    public async Task<ApiResult<ProductPlanDto>> CreateProductPlanAsync(
        string serviceProductId,
        CreateProductPlanRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans", request, ct);
        return await ToApiResultAsync<ProductPlanDto>(response, ct);
    }

    public async Task<ApiResult<ProductPlanDto>> UpdateProductPlanAsync(
        string serviceProductId,
        string planId,
        UpdateProductPlanRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync(
            $"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/{Uri.EscapeDataString(planId)}", request, ct);
        return await ToApiResultAsync<ProductPlanDto>(response, ct);
    }

    public async Task<(bool Success, string? ErrorMessage)> DeleteProductPlanAsync(
        string serviceProductId,
        string planId,
        CancellationToken ct = default)
    {
        var response = await http.DeleteAsync(
            $"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/{Uri.EscapeDataString(planId)}", ct);
        if (response.IsSuccessStatusCode)
            return (true, null);

        return (false, await GetErrorMessageAsync(response, ct) ?? "Failed to delete plan.");
    }

    /// <summary>Distinct plan names on a product's licenses, with counts (what still needs mapping).</summary>
    public async Task<ApiResult<List<ProductPlanUsageDto>>> GetProductPlanUsageAsync(
        string serviceProductId,
        CancellationToken ct = default)
    {
        var response = await http.GetAsync($"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/usage", ct);
        return await ToApiResultAsync<List<ProductPlanUsageDto>>(response, ct);
    }

    public async Task<ApiResult<PlanPriceChangePreviewDto>> PreviewPlanPriceChangeAsync(
        string serviceProductId,
        string planId,
        PlanPriceChangeRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/{Uri.EscapeDataString(planId)}/price-change/preview", request, ct);
        return await ToApiResultAsync<PlanPriceChangePreviewDto>(response, ct);
    }

    public async Task<ApiResult<SchedulePlanPriceChangeResultDto>> SchedulePlanPriceChangeAsync(
        string serviceProductId,
        string planId,
        SchedulePlanPriceChangeRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/{Uri.EscapeDataString(planId)}/price-change", request, ct);
        return await ToApiResultAsync<SchedulePlanPriceChangeResultDto>(response, ct);
    }

    public async Task<ApiResult<List<LicensePriceChangeDto>>> GetLicensePriceChangesAsync(string licenseId, CancellationToken ct = default)
    {
        var response = await http.GetAsync($"api/licenses/{Uri.EscapeDataString(licenseId)}/price-changes", ct);
        return await ToApiResultAsync<List<LicensePriceChangeDto>>(response, ct);
    }

    public async Task<ApiResult<LicensePriceChangeDto>> CancelLicensePriceChangeAsync(string licenseId, string priceChangeId, CancellationToken ct = default)
    {
        var response = await http.PostAsync(
            $"api/licenses/{Uri.EscapeDataString(licenseId)}/price-changes/{Uri.EscapeDataString(priceChangeId)}/cancel", null, ct);
        return await ToApiResultAsync<LicensePriceChangeDto>(response, ct);
    }

    public async Task<ApiResult<RemapProductPlanResultDto>> RemapProductPlanAsync(
        string serviceProductId,
        RemapProductPlanRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/serviceproducts/{Uri.EscapeDataString(serviceProductId)}/plans/remap", request, ct);
        return await ToApiResultAsync<RemapProductPlanResultDto>(response, ct);
    }

    public async Task<PagedResult<LicenseDto>> GetLicensesPagedAsync(
        string? customerId = null,
        int page = 1,
        int pageSize = 25,
        int? expiringWithinDays = null,
        string? serviceProductId = null,
        LicenseStatus? status = null,
        string? search = null,
        string? sortBy = null,
        bool sortDesc = false,
        CancellationToken ct = default,
        LicenseKind? kind = null)
    {
        var url = $"api/licenses?page={page}&pageSize={pageSize}";
        if (kind is not null)
            url += $"&kind={kind}";
        url += SortQuery(sortBy, sortDesc);
        if (!string.IsNullOrEmpty(customerId))
            url += $"&customerId={Uri.EscapeDataString(customerId)}";
        if (expiringWithinDays is > 0)
            url += $"&expiringWithinDays={expiringWithinDays.Value}";
        if (!string.IsNullOrEmpty(serviceProductId))
            url += $"&serviceProductId={Uri.EscapeDataString(serviceProductId)}";
        if (status is not null)
            url += $"&status={status}";
        if (!string.IsNullOrWhiteSpace(search))
            url += $"&search={Uri.EscapeDataString(search.Trim())}";

        return await GetJsonAsync<PagedResult<LicenseDto>>(url, ct)
            ?? new PagedResult<LicenseDto> { Items = [], TotalCount = 0, Page = page, PageSize = pageSize };
    }

    public async Task<LicenseDto?> GetLicenseAsync(string id, CancellationToken ct = default) =>
        await GetJsonAsync<LicenseDto>($"api/licenses/{id}", ct);

    public async Task<ApiResult<LicenseDto>> CreateLicenseAsync(
        CreateLicenseRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/licenses", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> UpdateLicenseAsync(
        string id,
        UpdateLicenseRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync($"api/licenses/{id}", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> ActivateLicenseAsync(
        string id,
        ActivateLicenseRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/licenses/{id}/activate", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> RenewLicenseAsync(
        string id,
        RenewLicenseRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/licenses/{id}/renew", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> ReactivateLicenseAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{id}/reactivate", null, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> SuspendLicenseAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{id}/suspend", null, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> RevokeLicenseAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{id}/revoke", null, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> RotateLicenseKeyAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{id}/rotate-key", null, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<IReadOnlyList<LicenseDeviceDto>> GetLicenseDevicesAsync(string id, CancellationToken ct = default) =>
        await GetJsonAsync<List<LicenseDeviceDto>>($"api/licenses/{Uri.EscapeDataString(id)}/devices", ct) ?? [];

    public async Task<ApiResult<LicenseDeviceDto>> ReleaseLicenseDeviceAsync(string id, string deviceId, CancellationToken ct = default)
    {
        var response = await http.PostAsync(
            $"api/licenses/{Uri.EscapeDataString(id)}/devices/{Uri.EscapeDataString(deviceId)}/release", null, ct);
        return await ToApiResultAsync<LicenseDeviceDto>(response, ct);
    }

    public async Task<ApiResult<ReleaseAllDevicesResultDto>> ReleaseAllLicenseDevicesAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{Uri.EscapeDataString(id)}/devices/release-all", null, ct);
        return await ToApiResultAsync<ReleaseAllDevicesResultDto>(response, ct);
    }

    public async Task<LicenseOptionsDto> GetLicenseOptionsAsync(CancellationToken ct = default) =>
        await GetJsonAsync<LicenseOptionsDto>("api/licenses/options", ct) ?? new LicenseOptionsDto();

    public async Task<ApiResult<LicenseDto>> ExtendTrialAsync(string id, ExtendTrialRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/licenses/{id}/extend-trial", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> MakeComplimentaryAsync(string id, MakeComplimentaryRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/licenses/{id}/complimentary", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public async Task<ApiResult<LicenseDto>> EndComplimentaryAsync(string id, EndComplimentaryRequest request, CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/licenses/{id}/end-complimentary", request, ct);
        return await ToApiResultAsync<LicenseDto>(response, ct);
    }

    public Task<ApiResult<LicenseDto>> ResendLicenseKeyAsync(string id, CancellationToken ct = default) =>
        RotateLicenseKeyAsync(id, ct);

    public async Task<PagedResult<InvoiceDto>> GetInvoicesPagedAsync(
        string? customerId = null,
        int page = 1,
        int pageSize = 25,
        bool unpaidOnly = false,
        InvoiceStatus? status = null,
        string? search = null,
        DateTime? issuedFrom = null,
        DateTime? issuedTo = null,
        string? sortBy = null,
        bool sortDesc = false,
        CancellationToken ct = default)
    {
        var url = $"api/invoices?page={page}&pageSize={pageSize}";
        url += SortQuery(sortBy, sortDesc);
        if (!string.IsNullOrEmpty(customerId))
            url += $"&customerId={Uri.EscapeDataString(customerId)}";
        if (unpaidOnly)
            url += "&unpaidOnly=true";
        if (status is not null)
            url += $"&status={status}";
        if (!string.IsNullOrWhiteSpace(search))
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        if (issuedFrom is not null)
            url += $"&issuedFrom={issuedFrom.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}";
        if (issuedTo is not null)
            url += $"&issuedTo={issuedTo.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}";

        return await GetJsonAsync<PagedResult<InvoiceDto>>(url, ct)
            ?? new PagedResult<InvoiceDto> { Items = [], TotalCount = 0, Page = page, PageSize = pageSize };
    }

    /// <summary>Server-side invoice aggregates (per currency) over all invoices, not just one page.</summary>
    public async Task<InvoiceStatsDto?> GetInvoiceStatsAsync(CancellationToken ct = default) =>
        await GetJsonAsync<InvoiceStatsDto>("api/invoices/stats", ct);

    /// <summary>The API caps page size at 100, so larger lookups must walk the pages.</summary>
    public const int MaxPageSize = 100;

    /// <summary>
    /// Reads every page of a paged endpoint (up to <paramref name="maxItems"/>), for lookups such as
    /// customer pickers where the API's page-size cap would otherwise silently truncate the list.
    /// </summary>
    public static async Task<List<T>> ReadAllPagesAsync<T>(
        Func<int, int, Task<PagedResult<T>>> fetchPage,
        int maxItems = 5000)
    {
        var all = new List<T>();
        for (var page = 1; all.Count < maxItems; page++)
        {
            var result = await fetchPage(page, MaxPageSize);
            all.AddRange(result.Items);
            if (result.Items.Count == 0 || all.Count >= result.TotalCount)
                break;
        }

        return all;
    }

    public Task<List<CustomerDto>> GetAllCustomersAsync(CancellationToken ct = default) =>
        ReadAllPagesAsync((page, size) => GetCustomersPagedAsync(page, size, ct: ct));

    public async Task<InvoiceDto?> GetInvoiceAsync(string id, CancellationToken ct = default) =>
        await GetJsonAsync<InvoiceDto>($"api/invoices/{id}", ct);

    /// <summary>Loads one invoice and distinguishes "doesn't exist" (404) from a failed request.</summary>
    public async Task<LookupResult<InvoiceDto>> LookupInvoiceAsync(string id, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/invoices/{Uri.EscapeDataString(id)}", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return LookupResult<InvoiceDto>.Missing();
            if (!response.IsSuccessStatusCode)
                return LookupResult<InvoiceDto>.Failed();

            var invoice = await response.Content.ReadFromJsonAsync<InvoiceDto>(cancellationToken: ct);
            return invoice is null ? LookupResult<InvoiceDto>.Failed() : LookupResult<InvoiceDto>.Found(invoice);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                       or NotSupportedException or OperationCanceledException)
        {
            return LookupResult<InvoiceDto>.Failed();
        }
    }

    public async Task<ApiResult<InvoiceDto>> CreateInvoiceAsync(
        CreateInvoiceRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync("api/invoices", request, ct);
        return await ToApiResultAsync<InvoiceDto>(response, ct);
    }

    /// <summary>The customer-facing pay link; Ok(null) when online payment isn't offered for the invoice.</summary>
    public async Task<ApiResult<string?>> GetPayLinkAsync(string id, CancellationToken ct = default)
    {
        var response = await http.GetAsync($"api/invoices/{id}/pay-link", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
            return ApiResult<string?>.Ok(null);
        var result = await ToApiResultAsync<PayLinkDto>(response, ct);
        return result.IsSuccess ? ApiResult<string?>.Ok(result.Data!.Url) : ApiResult<string?>.Fail(result.ErrorMessage ?? "Request failed.");
    }

    public async Task<ApiResult<InvoiceDto>> CreateRenewalInvoiceAsync(string licenseId, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/licenses/{licenseId}/renewal-invoice", null, ct);
        return await ToApiResultAsync<InvoiceDto>(response, ct);
    }

    public async Task<ApiResult<InvoiceDto>> VoidInvoiceAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/invoices/{id}/void", null, ct);
        return await ToApiResultAsync<InvoiceDto>(response, ct);
    }

    /// <summary>Whether online (Paystack) payments are enabled; null if the server could not be reached.</summary>
    /// <remarks>Cached for a minute (it only changes on deploy or a payment), so invoice pages don't re-fetch it.</remarks>
    public async Task<OnlinePaymentsStatusDto?> GetOnlinePaymentsStatusAsync(CancellationToken ct = default)
    {
        if (_paymentsStatus is { } cached && DateTime.UtcNow - _paymentsStatusAt < PaymentsStatusTtl)
            return cached;

        var status = await GetJsonAsync<OnlinePaymentsStatusDto>("api/payments/status", ct);
        if (status is not null)
        {
            _paymentsStatus = status;
            _paymentsStatusAt = DateTime.UtcNow;
        }
        return status;
    }

    /// <summary>Drops the cached payments status (e.g. after a payment so the dashboard total is fresh).</summary>
    public void InvalidateOnlinePaymentsStatus() => _paymentsStatus = null;

    private static readonly TimeSpan PaymentsStatusTtl = TimeSpan.FromMinutes(1);
    private OnlinePaymentsStatusDto? _paymentsStatus;
    private DateTime _paymentsStatusAt;

    public async Task<ApiResult<CheckoutSessionDto>> StartCheckoutAsync(string invoiceId, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/invoices/{Uri.EscapeDataString(invoiceId)}/checkout", null, ct);
        return await ToApiResultAsync<CheckoutSessionDto>(response, ct);
    }

    /// <summary>Asks the API to verify a checkout with Paystack. Quiet on failure (used for polling).</summary>
    public async Task<ApiResult<CheckoutStatusDto>> GetCheckoutStatusAsync(
        string invoiceId,
        string? reference,
        CancellationToken ct = default)
    {
        var url = $"api/invoices/{Uri.EscapeDataString(invoiceId)}/checkout/status";
        if (!string.IsNullOrWhiteSpace(reference))
            url += $"?reference={Uri.EscapeDataString(reference)}";
        try
        {
            var response = await http.GetAsync(url, ct);
            return await ToApiResultAsync<CheckoutStatusDto>(response, ct);
        }
        catch (HttpRequestException)
        {
            return ApiResult<CheckoutStatusDto>.Fail("Couldn't reach the server.");
        }
    }

    public async Task<ApiResult<InvoiceDto>> SendInvoiceAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/invoices/{id}/send", null, ct);
        return await ToApiResultAsync<InvoiceDto>(response, ct);
    }

    public async Task<List<EmailDeliveryDto>> GetEmailDeliveriesAsync(
        string? customerId = null,
        string? licenseId = null,
        string? invoiceId = null,
        CancellationToken ct = default)
    {
        var url = "api/email-deliveries?limit=100";
        if (!string.IsNullOrEmpty(customerId))
            url += $"&customerId={Uri.EscapeDataString(customerId)}";
        if (!string.IsNullOrEmpty(licenseId))
            url += $"&licenseId={Uri.EscapeDataString(licenseId)}";
        if (!string.IsNullOrEmpty(invoiceId))
            url += $"&invoiceId={Uri.EscapeDataString(invoiceId)}";
        return await GetJsonAsync<List<EmailDeliveryDto>>(url, ct) ?? [];
    }

    public async Task<ApiResult<EmailDeliveryDto>> RetryEmailDeliveryAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/email-deliveries/{id}/retry", null, ct);
        return await ToApiResultAsync<EmailDeliveryDto>(response, ct);
    }

    public async Task<ApiResult<ReceiptDto>> RecordReceiptAsync(
        string invoiceId,
        RecordReceiptRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync($"api/invoices/{invoiceId}/receipts", request, ct);
        return await ToApiResultAsync<ReceiptDto>(response, ct);
    }

    public async Task<ApiResult<ReceiptDto>> ReverseReceiptAsync(
        string invoiceId,
        string receiptId,
        ReverseReceiptRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/invoices/{invoiceId}/receipts/{receiptId}/reverse",
            request,
            ct);
        return await ToApiResultAsync<ReceiptDto>(response, ct);
    }

    public async Task<List<AuditLogDto>> GetAuditLogsAsync(
        string? customerId = null,
        string? licenseId = null,
        AuditAction? action = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        var url = $"api/audit-logs?limit={limit}";
        if (!string.IsNullOrEmpty(customerId))
            url += $"&customerId={Uri.EscapeDataString(customerId)}";
        if (!string.IsNullOrEmpty(licenseId))
            url += $"&licenseId={Uri.EscapeDataString(licenseId)}";
        if (action is not null)
            url += $"&action={action}";

        return await GetJsonAsync<List<AuditLogDto>>(url, ct) ?? [];
    }

    public async Task<PagedResult<AuditLogDto>> GetAuditLogsPagedAsync(
        int page = 1,
        int pageSize = 25,
        string? customerId = null,
        string? licenseId = null,
        string? invoiceId = null,
        AuditAction? action = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var url = $"api/audit-logs/paged?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(customerId))
            url += $"&customerId={Uri.EscapeDataString(customerId)}";
        if (!string.IsNullOrEmpty(licenseId))
            url += $"&licenseId={Uri.EscapeDataString(licenseId)}";
        if (!string.IsNullOrEmpty(invoiceId))
            url += $"&invoiceId={Uri.EscapeDataString(invoiceId)}";
        if (action is not null)
            url += $"&action={action}";
        if (!string.IsNullOrWhiteSpace(search))
            url += $"&search={Uri.EscapeDataString(search.Trim())}";

        return await GetJsonAsync<PagedResult<AuditLogDto>>(url, ct)
            ?? new PagedResult<AuditLogDto> { Items = [], TotalCount = 0, Page = page, PageSize = pageSize };
    }

    public async Task<AuditLogStatsDto?> GetAuditLogStatsAsync(CancellationToken ct = default) =>
        await GetJsonAsync<AuditLogStatsDto>("api/audit-logs/stats", ct);

    public async Task<ApiResult<ValidateLicenseResponse>> ValidateLicenseAsync(
        string integrationKey,
        ValidateLicenseRequest request,
        CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/licenses/validate");
        message.Headers.Add("X-Integration-Key", integrationKey);
        message.Content = JsonContent.Create(request);
        var response = await http.SendAsync(message, ct);
        return await ToApiResultAsync<ValidateLicenseResponse>(response, ct);
    }

    public async Task<List<IntegrationKeyDto>> GetIntegrationKeysAsync(
        string? serviceProductId = null,
        CancellationToken ct = default)
    {
        var url = "api/integration-keys";
        if (!string.IsNullOrEmpty(serviceProductId))
            url += $"?serviceProductId={Uri.EscapeDataString(serviceProductId)}";

        return await GetJsonAsync<List<IntegrationKeyDto>>(url, ct) ?? [];
    }

    public async Task<ApiResult<CreateIntegrationKeyResponse>> CreateIntegrationKeyAsync(
        string serviceProductId,
        CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/integration-keys?serviceProductId={serviceProductId}", null, ct);
        return await ToApiResultAsync<CreateIntegrationKeyResponse>(response, ct);
    }

    public async Task<ApiResult<IntegrationKeyDto>> RevokeIntegrationKeyAsync(string id, CancellationToken ct = default)
    {
        var response = await http.PostAsync($"api/integration-keys/{id}/revoke", null, ct);
        return await ToApiResultAsync<IntegrationKeyDto>(response, ct);
    }

    public async Task<InvoiceBrandDto?> GetInvoiceBrandAsync(CancellationToken ct = default) =>
        await GetJsonAsync<InvoiceBrandDto>("api/invoice-brand", ct);

    public async Task<ApiResult<InvoiceBrandDto>> UpdateInvoiceBrandAsync(
        UpdateInvoiceBrandRequest request,
        CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync("api/invoice-brand", request, ct);
        return await ToApiResultAsync<InvoiceBrandDto>(response, ct);
    }

    public async Task<string?> GetInvoiceBrandLogoDataUrlAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("api/invoice-brand/logo", ct);
        if (!response.IsSuccessStatusCode)
            return null;

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0)
            return null;

        var contentType = response.Content.Headers.ContentType?.MediaType ?? "image/png";
        return $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";
    }

    private async Task<ApiResult<T>> ToApiResultAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            T? data;
            try
            {
                data = await response.Content.ReadFromJsonAsync<T>(ct);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
            {
                return ApiResult<T>.Fail("The server returned an unexpected response.");
            }

            return data is null
                ? ApiResult<T>.Fail("Empty response from server.")
                : ApiResult<T>.Ok(data);
        }

        var (message, fieldErrors, code) = await ParseErrorBodyAsync(response, ct);
        return ApiResult<T>.Fail(message ?? "Request failed.", fieldErrors) with
        {
            StatusCode = response.StatusCode,
            ErrorCode = code
        };
    }

    public async Task<(string? Message, IReadOnlyDictionary<string, string[]>? FieldErrors)> ParseErrorAsync(
        HttpResponseMessage response,
        CancellationToken ct = default)
    {
        var (message, fieldErrors, _) = await ParseErrorBodyAsync(response, ct);
        return (message, fieldErrors);
    }

    private static async Task<(string? Message, IReadOnlyDictionary<string, string[]>? FieldErrors, string? Code)> ParseErrorBodyAsync(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        try
        {
            var err = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(ct);
            if (err is null)
                return (response.ReasonPhrase, null, null);

            IReadOnlyDictionary<string, string[]>? fieldErrors = err.Errors is { Count: > 0 }
                ? err.Errors
                : null;

            return (err.DisplayMessage ?? response.ReasonPhrase, fieldErrors, err.Code);
        }
        catch
        {
            return (response.ReasonPhrase, null, null);
        }
    }

    public async Task<string?> GetErrorMessageAsync(HttpResponseMessage response, CancellationToken ct = default)
    {
        var (message, _) = await ParseErrorAsync(response, ct);
        return message;
    }

    private static string SortQuery(string? sortBy, bool sortDesc) =>
        string.IsNullOrWhiteSpace(sortBy)
            ? ""
            : $"&sortBy={Uri.EscapeDataString(sortBy.Trim())}" + (sortDesc ? "&sortDesc=true" : "");
}
