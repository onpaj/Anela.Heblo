using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Users;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.CustomerOrders.UseCases.FindCustomerOrders;

/// <summary>
/// Finds a customer's orders by exact e-mail, optionally narrowed to one exact order number. It never
/// lists or searches across customers. An order number alone is rejected: the e-mail proves which
/// customer is being helped. When the order's e-mail does not match, the result is empty, the same
/// as for a missing order, so the lookup never confirms another customer's order.
/// </summary>
public class FindCustomerOrdersHandler : IRequestHandler<FindCustomerOrdersRequest, FindCustomerOrdersResponse>
{
    private readonly ICurrentUserService _user;
    private readonly ICustomerOrderSource _source;
    private readonly ILogger<FindCustomerOrdersHandler> _logger;

    public FindCustomerOrdersHandler(
        ICurrentUserService user,
        ICustomerOrderSource source,
        ILogger<FindCustomerOrdersHandler> logger)
    {
        _user = user;
        _source = source;
        _logger = logger;
    }

    public async Task<FindCustomerOrdersResponse> Handle(FindCustomerOrdersRequest request, CancellationToken cancellationToken)
    {
        if (!CustomerOrderAccess.CanRead(_user))
            return new FindCustomerOrdersResponse(ErrorCodes.Forbidden, CustomerOrderAccess.ForbiddenParams());

        var email = CustomerOrderLookupRules.NormalizeEmail(request.CustomerEmail);
        var orderCode = CustomerOrderLookupRules.NormalizeOrderCode(request.OrderNumber);

        if (email is null && orderCode is null)
            return Invalid("Provide the customer e-mail (and the order number, if known).");
        if (email is null)
            return Invalid(CustomerOrderLookupRules.EmailRequiredReason);
        if (email is not null && !CustomerOrderLookupRules.IsValidEmail(email))
            return Invalid("The customer e-mail must be one complete address (exact match, no wildcards).");
        if (orderCode is not null && !CustomerOrderLookupRules.IsValidOrderCode(orderCode))
            return Invalid("The order number must be a plain order code such as 2026001234.");

        try
        {
            return orderCode is not null
                ? await FindByCodeAsync(orderCode, email, cancellationToken)
                : await FindByEmailAsync(email, CustomerOrderLookupRules.ClampLimit(request.Limit), cancellationToken);
        }
        catch (Exception ex) when (CustomerOrderShoptetCalls.IsStoreFailure(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Customer order lookup failed against Shoptet");
            return new FindCustomerOrdersResponse(ErrorCodes.ShoptetApiError, new Dictionary<string, string>
            {
                ["Reason"] = "The e-shop did not answer. Try again in a moment.",
            });
        }
    }

    private async Task<FindCustomerOrdersResponse> FindByCodeAsync(string orderCode, string email, CancellationToken ct)
    {
        var order = await _source.GetByCodeAsync(orderCode, ct);
        if (order is null || !CustomerOrderLookupRules.EmailMatches(order.Email, email))
            return new FindCustomerOrdersResponse();

        var (packages, trackingUnavailable) = await CustomerOrderShoptetCalls.GetPackagesAsync(_source, order.Code, _logger, ct);
        return new FindCustomerOrdersResponse
        {
            Orders = [CustomerOrderMapper.ToDto(order, packages, trackingUnavailable: trackingUnavailable)],
            TotalMatches = 1,
        };
    }

    private async Task<FindCustomerOrdersResponse> FindByEmailAsync(string email, int limit, CancellationToken ct)
    {
        var list = await _source.FindByEmailAsync(email, CustomerOrderLookupRules.MaxListPages, ct);

        // The store filter is already exact; this check makes sure a filter change upstream can never leak another customer's orders.
        var matches = list.Orders
            .Where(o => CustomerOrderLookupRules.EmailMatches(o.Email, email))
            .OrderByDescending(o => o.CreationTime)
            .ToList();

        var response = new FindCustomerOrdersResponse
        {
            TotalMatches = matches.Count,
            MoreOrdersMayExist = list.Truncated,
        };

        foreach (var entry in matches.Take(limit))
        {
            var order = await _source.GetByCodeAsync(entry.Code, ct);
            if (order is null || !CustomerOrderLookupRules.EmailMatches(order.Email, email))
                continue;

            var (packages, trackingUnavailable) = await CustomerOrderShoptetCalls.GetPackagesAsync(_source, order.Code, _logger, ct);
            response.Orders.Add(CustomerOrderMapper.ToDto(order, packages, trackingUnavailable: trackingUnavailable));
        }

        return response;
    }

    private static FindCustomerOrdersResponse Invalid(string reason) =>
        new(ErrorCodes.CustomerOrdersInvalidLookup, new Dictionary<string, string> { ["Reason"] = reason });
}
