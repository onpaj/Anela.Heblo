namespace Anela.Heblo.Application.Features.CustomerOrders.Contracts;

/// <summary>Result of an e-mail lookup: the order headers found and whether the page cap cut the scan short.</summary>
public class CustomerOrderListResult
{
    public List<CustomerOrderListEntry> Orders { get; set; } = new();

    /// <summary>True when more orders exist beyond the scanned pages.</summary>
    public bool Truncated { get; set; }
}

/// <summary>One order header from the order list. The e-mail is kept only for the exact-match check.</summary>
public class CustomerOrderListEntry
{
    public string Code { get; set; } = string.Empty;
    public string? Email { get; set; }
    public DateTimeOffset? CreationTime { get; set; }
}

/// <summary>
/// One order as read from the store. <see cref="Email"/> exists only so the handler can check
/// ownership. The mapper never copies it into the response.
/// </summary>
public class CustomerOrderRecord
{
    public string Code { get; set; } = string.Empty;
    public string? Email { get; set; }
    public DateTimeOffset? CreationTime { get; set; }
    public int? StatusId { get; set; }
    public string? StatusName { get; set; }
    public bool? Paid { get; set; }
    public string? PaymentMethodName { get; set; }
    public string? ShippingMethodName { get; set; }
    public decimal? TotalWithVat { get; set; }
    public string? CurrencyCode { get; set; }
    public List<CustomerOrderLine> Lines { get; set; } = new();
}

public class CustomerOrderLine
{
    /// <summary>Shoptet itemType: product, product-set, gift, service, shipping, billing, discount-coupon, …</summary>
    public string? ItemType { get; set; }
    public string? Name { get; set; }
    public string? VariantName { get; set; }
    public decimal? Amount { get; set; }
    public string? AmountUnit { get; set; }
}

public class CustomerOrderHistoryEntry
{
    public DateTimeOffset? CreatedAt { get; set; }
    public string? Text { get; set; }
}

public class CustomerOrderPackage
{
    public string? ShipmentStatus { get; set; }
    public string? TrackingNumber { get; set; }
    public string? TrackingUrl { get; set; }
}
