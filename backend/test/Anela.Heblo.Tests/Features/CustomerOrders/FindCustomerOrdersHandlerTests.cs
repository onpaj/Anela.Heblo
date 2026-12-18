using Anela.Heblo.Application.Features.CustomerOrders;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.FindCustomerOrders;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Users;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Anela.Heblo.Tests.Features.CustomerOrders;

public class FindCustomerOrdersHandlerTests
{
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly Mock<ICustomerOrderSource> _source = new(MockBehavior.Strict);

    public FindCustomerOrdersHandlerTests()
    {
        _user.Setup(u => u.IsInRole(CustomerOrderAccess.RequiredRole)).Returns(true);
        _source.Setup(s => s.GetActivePackagesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomerOrderPackage>());
    }

    private FindCustomerOrdersHandler CreateHandler() =>
        new(_user.Object, _source.Object, NullLogger<FindCustomerOrdersHandler>.Instance);

    private static CustomerOrderRecord Order(string code, string? email, DateTimeOffset? created = null) => new()
    {
        Code = code,
        Email = email,
        CreationTime = created ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        StatusName = "Vyřizuje se",
        Lines = [new CustomerOrderLine { ItemType = "product", Name = "Sérum", Amount = 1 }],
    };

    private void SetupOrder(CustomerOrderRecord? order, string code) =>
        _source.Setup(s => s.GetByCodeAsync(code, It.IsAny<CancellationToken>())).ReturnsAsync(order);

    private void SetupList(params CustomerOrderListEntry[] entries) =>
        _source.Setup(s => s.FindByEmailAsync(It.IsAny<string>(), CustomerOrderLookupRules.MaxListPages, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomerOrderListResult { Orders = entries.ToList() });

    [Fact]
    public async Task WithoutPermission_ReturnsForbidden_AndDoesNotCallShoptet()
    {
        _user.Setup(u => u.IsInRole(CustomerOrderAccess.RequiredRole)).Returns(false);

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.Forbidden);
        result.Params!["RequiredRole"].Should().Be("customer.orders.read");
        _source.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", "")]
    [InlineData(null, "jana*@example.cz")]
    [InlineData(null, "%@example.cz")]
    [InlineData(null, "example.cz")]
    [InlineData(null, "jana@example.cz, petr@example.cz")]
    [InlineData("2026/001", "jana@example.cz")]
    public async Task InvalidInput_ReturnsInvalidLookup_AndDoesNotCallShoptet(string? orderNumber, string? email)
    {
        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { OrderNumber = orderNumber, CustomerEmail = email }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrdersInvalidLookup);
        _source.Verify(s => s.FindByEmailAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _source.Verify(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task ByOrderNumberWithoutEmail_IsRejected_AndDoesNotCallShoptet(string? email)
    {
        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = email }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrdersInvalidLookup);
        result.Params!["Reason"].Should().Be(CustomerOrderLookupRules.EmailRequiredReason);
        _source.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ByOrderNumberAndEmail_ReturnsTheOrder()
    {
        SetupOrder(Order("2026001", "jana@example.cz"), "2026001");

        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { OrderNumber = " #2026001 ", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeTrue();
        result.Orders.Should().ContainSingle().Which.OrderNumber.Should().Be("2026001");
        result.TotalMatches.Should().Be(1);
    }

    [Fact]
    public async Task ByOrderNumberAndMatchingEmail_IsCaseInsensitive()
    {
        SetupOrder(Order("2026001", "Jana@Example.cz"), "2026001");

        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "JANA@example.CZ" }, default);

        result.Orders.Should().ContainSingle();
    }

    [Fact]
    public async Task ByOrderNumberAndOtherCustomersEmail_ReturnsNothing_AndSkipsTracking()
    {
        SetupOrder(Order("2026001", "jana@example.cz"), "2026001");

        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "petr@example.cz" }, default);

        result.Success.Should().BeTrue();
        result.Orders.Should().BeEmpty();
        result.TotalMatches.Should().Be(0);
        _source.Verify(s => s.GetActivePackagesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ByUnknownOrderNumber_ReturnsNothing()
    {
        SetupOrder(null, "2026999");

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026999", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeTrue();
        result.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task ByEmail_PassesNormalizedEmail_AndReturnsNewestFirstUpToLimit()
    {
        var email = "jana@example.cz";
        SetupList(
            new CustomerOrderListEntry { Code = "A", Email = email, CreationTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) },
            new CustomerOrderListEntry { Code = "C", Email = email, CreationTime = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero) },
            new CustomerOrderListEntry { Code = "B", Email = email, CreationTime = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero) });
        SetupOrder(Order("C", email), "C");
        SetupOrder(Order("B", email), "B");

        var result = await CreateHandler().Handle(
            new FindCustomerOrdersRequest { CustomerEmail = "  JANA@example.cz ", Limit = 2 }, default);

        result.Orders.Select(o => o.OrderNumber).Should().Equal("C", "B");
        result.TotalMatches.Should().Be(3);
        _source.Verify(s => s.FindByEmailAsync(email, CustomerOrderLookupRules.MaxListPages, It.IsAny<CancellationToken>()), Times.Once);
        _source.Verify(s => s.GetByCodeAsync("A", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ByEmail_DropsOrdersOfOtherCustomers_EvenIfTheStoreReturnsThem()
    {
        SetupList(
            new CustomerOrderListEntry { Code = "MINE", Email = "jana@example.cz" },
            new CustomerOrderListEntry { Code = "OTHER", Email = "jana.novakova@example.cz" },
            new CustomerOrderListEntry { Code = "GUEST", Email = null });
        SetupOrder(Order("MINE", "jana@example.cz"), "MINE");

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { CustomerEmail = "jana@example.cz" }, default);

        result.Orders.Should().ContainSingle().Which.OrderNumber.Should().Be("MINE");
        result.TotalMatches.Should().Be(1);
        _source.Verify(s => s.GetByCodeAsync("OTHER", It.IsAny<CancellationToken>()), Times.Never);
        _source.Verify(s => s.GetByCodeAsync("GUEST", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ByEmail_SkipsAnOrderWhoseDetailEmailDiffers()
    {
        SetupList(new CustomerOrderListEntry { Code = "X", Email = "jana@example.cz" });
        SetupOrder(Order("X", "someone@else.cz"), "X");

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { CustomerEmail = "jana@example.cz" }, default);

        result.Orders.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, CustomerOrderLookupRules.DefaultLimit)]
    [InlineData(0, 1)]
    [InlineData(50, CustomerOrderLookupRules.MaxLimit)]
    public async Task ByEmail_ClampsLimit(int? limit, int expected)
    {
        var entries = Enumerable.Range(1, 20)
            .Select(i => new CustomerOrderListEntry { Code = $"O{i}", Email = "jana@example.cz", CreationTime = DateTimeOffset.UnixEpoch.AddDays(i) })
            .ToArray();
        SetupList(entries);
        _source.Setup(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string code, CancellationToken _) => Order(code, "jana@example.cz"));

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { CustomerEmail = "jana@example.cz", Limit = limit }, default);

        result.Orders.Should().HaveCount(expected);
        result.TotalMatches.Should().Be(20);
    }

    [Fact]
    public async Task ByEmail_ReportsTruncatedScan()
    {
        _source.Setup(s => s.FindByEmailAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomerOrderListResult { Truncated = true });

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { CustomerEmail = "jana@example.cz" }, default);

        result.MoreOrdersMayExist.Should().BeTrue();
    }

    [Fact]
    public async Task ShipmentsFailure_StillReturnsOrder_FlaggedTrackingUnavailable()
    {
        SetupOrder(Order("2026001", "jana@example.cz"), "2026001");
        _source.Setup(s => s.GetActivePackagesAsync("2026001", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("delivery api disabled"));

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeTrue();
        var order = result.Orders.Should().ContainSingle().Subject;
        order.TrackingUnavailable.Should().BeTrue();
        order.Tracking.Should().BeEmpty();
    }

    [Fact]
    public async Task HttpClientTimeout_ReturnsShoptetApiError()
    {
        _source.Setup(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("timeout"));

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.ShoptetApiError);
    }

    [Fact]
    public async Task UnparsableResponse_ReturnsShoptetApiError()
    {
        _source.Setup(s => s.FindByEmailAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new System.Text.Json.JsonException("bad"));

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.ShoptetApiError);
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _source.Setup(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var act = () => CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ShoptetFailure_ReturnsShoptetApiError()
    {
        _source.Setup(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("boom"));

        var result = await CreateHandler().Handle(new FindCustomerOrdersRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.ShoptetApiError);
        result.Params!["Reason"].Should().NotContain("boom");
    }
}
