namespace Anela.Heblo.Application.Features.CustomerOrders.Contracts;

/// <summary>
/// What customer care may see about an order. This class deliberately has no addresses, phone,
/// e-mail, notes or remarks, purchase prices, admin URL or payment link.
/// </summary>
public class CustomerOrderDto
{
    public string OrderNumber { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public string? Status { get; set; }
    public decimal? TotalWithVat { get; set; }
    public string? Currency { get; set; }

    /// <summary>Shoptet's paid flag; null when the store does not say.</summary>
    public bool? IsPaid { get; set; }
    public string? PaymentMethod { get; set; }
    public string? ShippingMethod { get; set; }
    public List<CustomerOrderItemDto> Items { get; set; } = new();
    public List<CustomerOrderTrackingDto> Tracking { get; set; } = new();

    /// <summary>True when the shipments lookup failed, so an empty <see cref="Tracking"/> does not mean "not shipped yet".</summary>
    public bool TrackingUnavailable { get; set; }

    /// <summary>
    /// Filled by GetCustomerOrder only; empty in FindCustomerOrders results. Oldest first, limited to
    /// the most recent <see cref="CustomerOrderMapper.MaxStatusHistoryEntries"/> status changes.
    /// </summary>
    public List<CustomerOrderStatusChangeDto> StatusHistory { get; set; } = new();

    /// <summary>True when older status changes were left out of <see cref="StatusHistory"/>.</summary>
    public bool StatusHistoryTruncated { get; set; }
}

public class CustomerOrderItemDto
{
    public string? Name { get; set; }
    public string? Variant { get; set; }
    public decimal? Quantity { get; set; }
    public string? Unit { get; set; }

    /// <summary>"product", "product-set", "gift" or "service".</summary>
    public string? ItemType { get; set; }
}

public class CustomerOrderTrackingDto
{
    public string? TrackingNumber { get; set; }
    public string? TrackingUrl { get; set; }
    public string? ShipmentStatus { get; set; }
}

public class CustomerOrderStatusChangeDto
{
    public DateTimeOffset? At { get; set; }
    public string? Text { get; set; }
}
