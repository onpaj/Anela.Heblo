using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.CustomerOrders.UseCases.FindCustomerOrders;

public class FindCustomerOrdersRequest : IRequest<FindCustomerOrdersResponse>
{
    /// <summary>Exact order number. Optional when <see cref="CustomerEmail"/> is given.</summary>
    public string? OrderNumber { get; set; }

    /// <summary>Exact customer e-mail. Optional when <see cref="OrderNumber"/> is given.</summary>
    public string? CustomerEmail { get; set; }

    /// <summary>Most recent orders to return for an e-mail lookup, 1–10 (default 5).</summary>
    public int? Limit { get; set; }
}

public class FindCustomerOrdersResponse : BaseResponse
{
    /// <summary>Newest first.</summary>
    public List<CustomerOrderDto> Orders { get; set; } = new();

    /// <summary>How many orders matched before <see cref="FindCustomerOrdersRequest.Limit"/> was applied.</summary>
    public int TotalMatches { get; set; }

    /// <summary>True when the scan stopped at the page cap, so older orders may exist beyond <see cref="TotalMatches"/>.</summary>
    public bool MoreOrdersMayExist { get; set; }

    public FindCustomerOrdersResponse() : base() { }

    public FindCustomerOrdersResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null)
        : base(errorCode, parameters) { }
}
