using System.ComponentModel;
using System.Text.Json;
using Anela.Heblo.API.Infrastructure.Json;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.FindCustomerOrders;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.GetCustomerOrder;
using Anela.Heblo.Application.Shared;
using MediatR;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Anela.Heblo.API.MCP.Tools;

/// <summary>
/// Read-only customer order lookups for customer care. The <c>Customer_Orders</c> permission
/// (customer.orders.read) is enforced in the handlers, so these tools deliberately do not call EnsureFeatureAccess.
/// </summary>
[McpServerToolType]
public class CustomerOrdersMcpTools
{
    private readonly IMediator _mediator;

    public CustomerOrdersMcpTools(IMediator mediator)
    {
        _mediator = mediator;
    }

    [McpServerTool]
    [Description(
        "Find a customer's e-shop (anela.cz) orders to answer questions such as 'where is my order?', delivery, payment or " +
        "returns. The EXACT customer e-mail is required; add the EXACT order number to fetch just that order. There is no " +
        "partial or wildcard search and no listing across customers. An order number without the e-mail is rejected, and an " +
        "order that does not belong to the e-mail is not returned. " +
        "Returns the newest orders first with order number, date, status, items (name, variant, quantity), total, paid flag, " +
        "payment and shipping method, and tracking number/link when the parcel has been handed over. Read-only.")]
    public async Task<string> FindCustomerOrders(
        [Description("Optional exact order number, e.g. '2026001234'. It must belong to customerEmail.")] string? orderNumber = null,
        [Description("Required. Exact customer e-mail the orders were placed with (the e-mail of the customer you are replying to).")] string? customerEmail = null,
        [Description("For an e-mail lookup: how many most recent orders to return, 1-10 (default 5).")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new FindCustomerOrdersRequest
        {
            OrderNumber = orderNumber,
            CustomerEmail = customerEmail,
            Limit = limit,
        }, cancellationToken);
        EnsureSuccess(response);

        return JsonSerializer.Serialize(new
        {
            response.Orders,
            response.TotalMatches,
            response.MoreOrdersMayExist,
        }, McpJsonOptions.Default);
    }

    [McpServerTool]
    [Description(
        "Get one e-shop order by its EXACT order number and the EXACT customer e-mail: the same fields as FindCustomerOrders " +
        "plus the status history (Shoptet-generated status changes with time). Both are required. If the order does not " +
        "belong to the e-mail, it is reported as not found. Read-only.")]
    public async Task<string> GetCustomerOrder(
        [Description("Exact order number, e.g. '2026001234'.")] string orderNumber,
        [Description("Required. Exact customer e-mail the order must belong to (the customer you are replying to).")] string? customerEmail = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetCustomerOrderRequest
        {
            OrderNumber = orderNumber,
            CustomerEmail = customerEmail,
        }, cancellationToken);
        EnsureSuccess(response);

        return JsonSerializer.Serialize(response.Order, McpJsonOptions.Default);
    }

    private static void EnsureSuccess(BaseResponse response)
    {
        if (response.Success)
            return;

        var code = response.ErrorCode?.ToString() ?? "UNKNOWN_ERROR";
        var p = response.Params ?? new Dictionary<string, string>();
        var detail = response.ErrorCode switch
        {
            ErrorCodes.Forbidden =>
                $"You do not have permission to look up customer orders (requires {p.GetValueOrDefault("RequiredRole")}). Ask an administrator to grant it in Heblo access settings.",
            ErrorCodes.CustomerOrdersInvalidLookup => p.GetValueOrDefault("Reason") ?? "Invalid lookup.",
            ErrorCodes.CustomerOrderNotFound =>
                $"No order '{p.GetValueOrDefault("OrderNumber")}' was found for this lookup. Check the number with the customer.",
            ErrorCodes.ShoptetApiError => p.GetValueOrDefault("Reason") ?? "The e-shop is temporarily unavailable.",
            _ => "Customer order lookup failed.",
        };
        throw new McpException($"[{code}] {detail}");
    }
}
