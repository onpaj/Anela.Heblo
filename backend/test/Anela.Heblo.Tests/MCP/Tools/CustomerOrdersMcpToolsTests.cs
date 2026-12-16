using System.Text.Json;
using Anela.Heblo.API.Infrastructure.Json;
using Anela.Heblo.API.MCP.Tools;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.FindCustomerOrders;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.GetCustomerOrder;
using Anela.Heblo.Application.Shared;
using MediatR;
using ModelContextProtocol;
using Moq;

namespace Anela.Heblo.Tests.MCP.Tools;

public class CustomerOrdersMcpToolsTests
{
    private readonly Mock<IMediator> _mediator = new();

    private CustomerOrdersMcpTools CreateTools() => new(_mediator.Object);

    [Fact]
    public async Task FindCustomerOrders_MapsParameters_AndSerializesResult()
    {
        _mediator.Setup(m => m.Send(
                It.Is<FindCustomerOrdersRequest>(r => r.OrderNumber == "2026001" && r.CustomerEmail == "jana@example.cz" && r.Limit == 3),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FindCustomerOrdersResponse
            {
                Orders = [new CustomerOrderDto { OrderNumber = "2026001", Status = "Odesláno" }],
                TotalMatches = 1,
            });

        var json = await CreateTools().FindCustomerOrders("2026001", "jana@example.cz", 3);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("TotalMatches").GetInt32());
        Assert.Equal("2026001", root.GetProperty("Orders")[0].GetProperty("OrderNumber").GetString());
        Assert.False(root.GetProperty("MoreOrdersMayExist").GetBoolean());
    }

    [Fact]
    public async Task GetCustomerOrder_ReturnsOrderJson()
    {
        _mediator.Setup(m => m.Send(It.Is<GetCustomerOrderRequest>(r => r.OrderNumber == "2026001" && r.CustomerEmail == "jana@example.cz"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetCustomerOrderResponse { Order = new CustomerOrderDto { OrderNumber = "2026001" } });

        var json = await CreateTools().GetCustomerOrder("2026001", "jana@example.cz");

        var order = JsonSerializer.Deserialize<CustomerOrderDto>(json, McpJsonOptions.Default);
        Assert.Equal("2026001", order!.OrderNumber);
    }

    [Fact]
    public async Task Forbidden_ThrowsMcpException_NamingTheRole()
    {
        _mediator.Setup(m => m.Send(It.IsAny<FindCustomerOrdersRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FindCustomerOrdersResponse(ErrorCodes.Forbidden,
                new Dictionary<string, string> { ["RequiredRole"] = "customer.orders.read" }));

        var ex = await Assert.ThrowsAsync<McpException>(() => CreateTools().FindCustomerOrders(customerEmail: "jana@example.cz"));

        Assert.Contains("Forbidden", ex.Message);
        Assert.Contains("customer.orders.read", ex.Message);
    }

    [Fact]
    public async Task NotFound_ThrowsMcpException()
    {
        _mediator.Setup(m => m.Send(It.IsAny<GetCustomerOrderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetCustomerOrderResponse(ErrorCodes.CustomerOrderNotFound,
                new Dictionary<string, string> { ["OrderNumber"] = "2026999" }));

        var ex = await Assert.ThrowsAsync<McpException>(() => CreateTools().GetCustomerOrder("2026999"));

        Assert.Contains("CustomerOrderNotFound", ex.Message);
        Assert.Contains("2026999", ex.Message);
    }

    [Fact]
    public async Task InvalidLookup_ThrowsMcpException_WithReason()
    {
        _mediator.Setup(m => m.Send(It.IsAny<FindCustomerOrdersRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FindCustomerOrdersResponse(ErrorCodes.CustomerOrdersInvalidLookup,
                new Dictionary<string, string> { ["Reason"] = "Provide an order number, a customer e-mail, or both." }));

        var ex = await Assert.ThrowsAsync<McpException>(() => CreateTools().FindCustomerOrders());

        Assert.Contains("Provide an order number", ex.Message);
    }
}
