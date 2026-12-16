using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Users;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.CustomerOrders.UseCases.GetCustomerOrder;

/// <summary>
/// One order by exact order number, with tracking and the Shoptet-generated status history.
/// The customer e-mail is required: when it does not match the order, the response is the same
/// not-found as for a missing order, so a number alone never reveals another customer's order.
/// </summary>
public class GetCustomerOrderHandler : IRequestHandler<GetCustomerOrderRequest, GetCustomerOrderResponse>
{
    private readonly ICurrentUserService _user;
    private readonly ICustomerOrderSource _source;
    private readonly ILogger<GetCustomerOrderHandler> _logger;

    public GetCustomerOrderHandler(
        ICurrentUserService user,
        ICustomerOrderSource source,
        ILogger<GetCustomerOrderHandler> logger)
    {
        _user = user;
        _source = source;
        _logger = logger;
    }

    public async Task<GetCustomerOrderResponse> Handle(GetCustomerOrderRequest request, CancellationToken cancellationToken)
    {
        if (!CustomerOrderAccess.CanRead(_user))
            return new GetCustomerOrderResponse(ErrorCodes.Forbidden, CustomerOrderAccess.ForbiddenParams());

        var orderCode = CustomerOrderLookupRules.NormalizeOrderCode(request.OrderNumber);
        var email = CustomerOrderLookupRules.NormalizeEmail(request.CustomerEmail);

        if (orderCode is null || !CustomerOrderLookupRules.IsValidOrderCode(orderCode))
            return Invalid("The order number must be a plain order code such as 2026001234.");
        if (email is null)
            return Invalid(CustomerOrderLookupRules.EmailRequiredReason);
        if (!CustomerOrderLookupRules.IsValidEmail(email))
            return Invalid("The customer e-mail must be one complete address (exact match, no wildcards).");

        try
        {
            var order = await _source.GetByCodeAsync(orderCode, cancellationToken);
            if (order is null || !CustomerOrderLookupRules.EmailMatches(order.Email, email))
            {
                return new GetCustomerOrderResponse(ErrorCodes.CustomerOrderNotFound, new Dictionary<string, string>
                {
                    ["OrderNumber"] = orderCode,
                });
            }

            var (packages, trackingUnavailable) = await CustomerOrderShoptetCalls.GetPackagesAsync(_source, order.Code, _logger, cancellationToken);
            var history = await _source.GetSystemHistoryAsync(order.Code, cancellationToken);

            return new GetCustomerOrderResponse { Order = CustomerOrderMapper.ToDto(order, packages, history, trackingUnavailable) };
        }
        catch (Exception ex) when (CustomerOrderShoptetCalls.IsStoreFailure(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Customer order {OrderCode} lookup failed against Shoptet", orderCode);
            return new GetCustomerOrderResponse(ErrorCodes.ShoptetApiError, new Dictionary<string, string>
            {
                ["Reason"] = "The e-shop did not answer. Try again in a moment.",
            });
        }
    }

    private static GetCustomerOrderResponse Invalid(string reason) =>
        new(ErrorCodes.CustomerOrdersInvalidLookup, new Dictionary<string, string> { ["Reason"] = reason });
}
