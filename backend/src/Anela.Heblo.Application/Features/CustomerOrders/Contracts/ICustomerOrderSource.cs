namespace Anela.Heblo.Application.Features.CustomerOrders.Contracts;

/// <summary>
/// Read-only view of e-shop orders for customer care. Every member is a GET against the live
/// Shoptet store. This contract deliberately has no write members, so the customer-order use
/// cases cannot change an order. Implemented by the ShoptetApi adapter.
/// </summary>
public interface ICustomerOrderSource
{
    /// <summary>
    /// Orders placed with exactly this e-mail (GET /api/orders?email=, exact and case-insensitive,
    /// shoptet-api.md §3.8). Scans at most <paramref name="maxPages"/> pages of 50 orders.
    /// </summary>
    Task<CustomerOrderListResult> FindByEmailAsync(string email, int maxPages, CancellationToken ct = default);

    /// <summary>GET /api/orders/{code}. Returns null when the order does not exist.</summary>
    Task<CustomerOrderRecord?> GetByCodeAsync(string orderCode, CancellationToken ct = default);

    /// <summary>
    /// Shoptet-generated history entries only (GET /api/orders/{code}/history, <c>system=true</c>),
    /// such as status changes. Entries written by staff are never returned, because they can hold internal notes.
    /// </summary>
    Task<IReadOnlyList<CustomerOrderHistoryEntry>> GetSystemHistoryAsync(string orderCode, CancellationToken ct = default);

    /// <summary>Packages of the order's active (not cancelled) shipments (GET /api/shipments?orderCode=).</summary>
    Task<IReadOnlyList<CustomerOrderPackage>> GetActivePackagesAsync(string orderCode, CancellationToken ct = default);
}
