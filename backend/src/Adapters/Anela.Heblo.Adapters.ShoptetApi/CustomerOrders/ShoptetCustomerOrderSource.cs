using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anela.Heblo.Adapters.ShoptetApi.Analytics.Model;
using Anela.Heblo.Adapters.ShoptetApi.CustomerOrders.Model;
using Anela.Heblo.Adapters.ShoptetApi.Shipments.Dto;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;

namespace Anela.Heblo.Adapters.ShoptetApi.CustomerOrders;

/// <summary>
/// Read-only Shoptet access for customer-care order lookups. It sends only GET requests: the
/// order list filtered by e-mail, the order detail, its history and its shipments. Endpoints
/// and quirks are in docs/integrations/shoptet-api.md (§3.8, §3.9, §7 and §11).
/// </summary>
public partial class ShoptetCustomerOrderSource : ICustomerOrderSource
{
    /// <summary>Shoptet caps itemsPerPage at 50 on /api/orders.</summary>
    private const int ItemsPerPage = 50;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly HashSet<string> DeadShipmentStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "canceled",
        "cancel_requested",
        "deleted",
        "request_failed",
    };

    private readonly HttpClient _http;

    public ShoptetCustomerOrderSource(HttpClient http)
    {
        _http = http;
    }

    public async Task<CustomerOrderListResult> FindByEmailAsync(string email, int maxPages, CancellationToken ct = default)
    {
        var result = new CustomerOrderListResult();
        var encodedEmail = Uri.EscapeDataString(email);

        for (var page = 1; page <= maxPages; page++)
        {
            var url = $"/api/orders?email={encodedEmail}&itemsPerPage={ItemsPerPage}&page={page}";
            var parsed = await GetAsync<ShoptetCustomerOrderListResponse>(url, ct);
            var data = parsed?.Data;
            // A 404 or empty body means there is nothing more to read, not that the page cap was hit.
            if (data is null)
                return result;

            result.Orders.AddRange(data.Orders.Select(o => new CustomerOrderListEntry
            {
                Code = o.Code,
                Email = o.Email,
                CreationTime = o.CreationTime,
            }));

            var pageCount = data.Paginator?.PageCount ?? page;
            if (page >= pageCount)
                return result;
        }

        // Exited the loop on the page cap, not on the last page.
        result.Truncated = true;
        return result;
    }

    public async Task<CustomerOrderRecord?> GetByCodeAsync(string orderCode, CancellationToken ct = default)
    {
        var parsed = await GetAsync<ShoptetOrderDetailResponse>($"/api/orders/{Uri.EscapeDataString(orderCode)}", ct);
        var order = parsed?.Data?.Order;
        if (order is null)
            return null;

        return new CustomerOrderRecord
        {
            Code = order.Code,
            Email = order.Email,
            CreationTime = order.CreationTime,
            StatusId = order.Status?.Id,
            StatusName = order.Status?.Name,
            Paid = order.Paid,
            PaymentMethodName = order.PaymentMethod?.Name,
            ShippingMethodName = order.Shipping?.Name,
            TotalWithVat = order.Price?.WithVat,
            CurrencyCode = order.Price?.CurrencyCode,
            Lines = order.Items.Select(i => new CustomerOrderLine
            {
                ItemType = i.ItemType,
                Name = i.Name,
                VariantName = i.VariantName,
                Amount = i.Amount,
                AmountUnit = i.AmountUnit,
            }).ToList(),
        };
    }

    public async Task<IReadOnlyList<CustomerOrderHistoryEntry>> GetSystemHistoryAsync(string orderCode, CancellationToken ct = default)
    {
        var parsed = await GetAsync<ShoptetOrderHistoryResponse>(
            $"/api/orders/{Uri.EscapeDataString(orderCode)}/history?system=true", ct);

        // The system flag is NOT enough: a remark posted through the API with type "system" comes back as
        // system=true / type=system, indistinguishable from a real status change (verified on the test store,
        // shoptet-api.md §7). System entries also include "e-mail sent to <address>" lines. So only entries
        // whose text is exactly Shoptet's status-change line are returned. Anything else is dropped (fail closed).
        return (parsed?.Data?.OrderHistory ?? [])
            .Where(h => h.System == true && h.Text is not null && StatusChangeText().IsMatch(h.Text))
            .Select(h => new CustomerOrderHistoryEntry { CreatedAt = h.CreationTime, Text = h.Text })
            .ToList();
    }

    /// <summary>Shoptet's own status-change history line, e.g. <c>Stav objednávky změněn na "Vyřizuje se"</c>.</summary>
    [GeneratedRegex("""^Stav objednávky změněn na "[^"\r\n]{1,100}"\z""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex StatusChangeText();

    public async Task<IReadOnlyList<CustomerOrderPackage>> GetActivePackagesAsync(string orderCode, CancellationToken ct = default)
    {
        var parsed = await GetAsync<ShoptetShipmentListResponse>(
            $"/api/shipments?orderCode={Uri.EscapeDataString(orderCode)}", ct);

        if (parsed?.Errors is { Count: > 0 })
            throw new HttpRequestException(
                $"Shoptet Delivery API error for order {orderCode}: {string.Join("; ", parsed.Errors.Select(e => e.Message))}");

        return (parsed?.Data?.Items ?? [])
            .Where(s => s.Status is null || !DeadShipmentStatuses.Contains(s.Status))
            .SelectMany(s => (s.Packages ?? []).Select(p => new CustomerOrderPackage
            {
                ShipmentStatus = s.Status,
                TrackingNumber = p.TrackingNumber,
                TrackingUrl = p.TrackingUrl,
            }))
            .ToList();
    }

    /// <summary>GET and deserialise. A 404 means "nothing there" and returns null. Any other non-2xx throws.</summary>
    private async Task<T?> GetAsync<T>(string url, CancellationToken ct) where T : class
    {
        using var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"GET {url.Split('?')[0]} returned {(int)response.StatusCode}", null, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct);
    }
}
