using System.Text.Json;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.CustomerOrders;

/// <summary>Failure handling shared by the customer-order handlers.</summary>
internal static class CustomerOrderShoptetCalls
{
    /// <summary>
    /// True for failures of the store call itself: a non-2xx answer, a body that does not parse, or an
    /// HttpClient timeout. A cancellation the caller asked for is not a store failure.
    /// </summary>
    public static bool IsStoreFailure(Exception ex, CancellationToken ct) => ex switch
    {
        HttpRequestException => true,
        JsonException => true,
        OperationCanceledException => !ct.IsCancellationRequested,
        _ => false,
    };

    /// <summary>
    /// Tracking is best-effort. If the shipments call fails, the order is still returned with
    /// <c>TrackingUnavailable = true</c> instead of failing the whole lookup.
    /// </summary>
    public static async Task<(IReadOnlyList<CustomerOrderPackage> Packages, bool Unavailable)> GetPackagesAsync(
        ICustomerOrderSource source, string orderCode, ILogger logger, CancellationToken ct)
    {
        try
        {
            return (await source.GetActivePackagesAsync(orderCode, ct), false);
        }
        catch (Exception ex) when (IsStoreFailure(ex, ct))
        {
            logger.LogWarning(ex, "Shipments lookup for customer order {OrderCode} failed; returning the order without tracking", orderCode);
            return ([], true);
        }
    }
}
