using System.Text.Json.Serialization;
using Anela.Heblo.Adapters.ShoptetApi.Analytics.Model;

namespace Anela.Heblo.Adapters.ShoptetApi.CustomerOrders.Model;

/// <summary>GET /api/orders?email= — the list fields the customer-order lookup needs (shoptet-api.md §3.5/§3.8).</summary>
public class ShoptetCustomerOrderListResponse
{
    [JsonPropertyName("data")] public ShoptetCustomerOrderListData? Data { get; set; }
}

public class ShoptetCustomerOrderListData
{
    [JsonPropertyName("orders")] public List<ShoptetCustomerOrderListItemDto> Orders { get; set; } = new();
    [JsonPropertyName("paginator")] public ShoptetPaginatorDto? Paginator { get; set; }
}

public class ShoptetCustomerOrderListItemDto
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("creationTime")][JsonConverter(typeof(ShoptetDateTimeOffsetConverter))] public DateTimeOffset? CreationTime { get; set; }
}

/// <summary>GET /api/orders/{code}/history (shoptet-api.md §7, "Read history for one order").</summary>
public class ShoptetOrderHistoryResponse
{
    [JsonPropertyName("data")] public ShoptetOrderHistoryData? Data { get; set; }
}

public class ShoptetOrderHistoryData
{
    [JsonPropertyName("orderHistory")] public List<ShoptetOrderHistoryEntryDto> OrderHistory { get; set; } = new();
}

public class ShoptetOrderHistoryEntryDto
{
    [JsonPropertyName("creationTime")][JsonConverter(typeof(ShoptetDateTimeOffsetConverter))] public DateTimeOffset? CreationTime { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }

    /// <summary>True for entries Shoptet generated itself (e.g. status changes); false for anything written by staff or the API.</summary>
    [JsonPropertyName("system")] public bool? System { get; set; }
}
