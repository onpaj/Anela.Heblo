using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.CustomerOrders.UseCases.GetCustomerOrder;

public class GetCustomerOrderRequest : IRequest<GetCustomerOrderResponse>
{
    /// <summary>Exact order number (required).</summary>
    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>Optional e-mail the order must belong to (exact match). If it does not match, the response is not-found.</summary>
    public string? CustomerEmail { get; set; }
}

public class GetCustomerOrderResponse : BaseResponse
{
    public CustomerOrderDto? Order { get; set; }

    public GetCustomerOrderResponse() : base() { }

    public GetCustomerOrderResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null)
        : base(errorCode, parameters) { }
}
