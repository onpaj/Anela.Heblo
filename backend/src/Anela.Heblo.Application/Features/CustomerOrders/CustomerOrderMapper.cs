using Anela.Heblo.Application.Features.CustomerOrders.Contracts;

namespace Anela.Heblo.Application.Features.CustomerOrders;

/// <summary>
/// Builds the customer-care view of an order. This is the one place that decides which fields leave
/// Heblo: no e-mail, addresses, notes or internal prices.
/// </summary>
public static class CustomerOrderMapper
{
    /// <summary>
    /// The lines a customer ordered. Shipping, payment surcharge and discount lines are left out:
    /// the shipping and payment methods and the order total already cover them.
    /// </summary>
    private static readonly HashSet<string> MerchandiseItemTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "product",
        "product-set",
        "gift",
        "service",
    };

    /// <summary>
    /// How many status changes GetCustomerOrder returns. Noisy orders can flip status hundreds of
    /// times (robots, back-office corrections); customer care only needs the recent ones.
    /// </summary>
    public const int MaxStatusHistoryEntries = 20;

    public static CustomerOrderDto ToDto(
        CustomerOrderRecord order,
        IReadOnlyList<CustomerOrderPackage> packages,
        IReadOnlyList<CustomerOrderHistoryEntry>? history = null,
        bool trackingUnavailable = false)
    {
        var statusHistory = (history ?? [])
            .OrderByDescending(h => h.CreatedAt)
            .ToList();

        return new CustomerOrderDto
        {
            OrderNumber = order.Code,
            CreatedAt = order.CreationTime,
            Status = order.StatusName,
            TotalWithVat = order.TotalWithVat,
            Currency = order.CurrencyCode,
            IsPaid = order.Paid,
            PaymentMethod = order.PaymentMethodName,
            ShippingMethod = order.ShippingMethodName,
            Items = order.Lines
                .Where(l => l.ItemType is not null && MerchandiseItemTypes.Contains(l.ItemType))
                .Select(l => new CustomerOrderItemDto
                {
                    Name = l.Name,
                    Variant = l.VariantName,
                    Quantity = l.Amount,
                    Unit = l.AmountUnit,
                    ItemType = l.ItemType,
                })
                .ToList(),
            Tracking = packages
                .Where(p => !string.IsNullOrWhiteSpace(p.TrackingNumber) || !string.IsNullOrWhiteSpace(p.TrackingUrl))
                .Select(p => new CustomerOrderTrackingDto
                {
                    TrackingNumber = p.TrackingNumber,
                    TrackingUrl = p.TrackingUrl,
                    ShipmentStatus = p.ShipmentStatus,
                })
                .ToList(),
            TrackingUnavailable = trackingUnavailable,
            StatusHistory = statusHistory
                .Take(MaxStatusHistoryEntries)
                .OrderBy(h => h.CreatedAt)
                .Select(h => new CustomerOrderStatusChangeDto { At = h.CreatedAt, Text = h.Text })
                .ToList(),
            StatusHistoryTruncated = statusHistory.Count > MaxStatusHistoryEntries,
        };
    }
}
