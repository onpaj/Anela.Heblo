using Anela.Heblo.Application.Features.CustomerOrders;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Features.CustomerOrders.UseCases.GetCustomerOrder;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Users;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Anela.Heblo.Tests.Features.CustomerOrders;

public class GetCustomerOrderHandlerTests
{
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly Mock<ICustomerOrderSource> _source = new(MockBehavior.Strict);

    public GetCustomerOrderHandlerTests()
    {
        _user.Setup(u => u.IsInRole(CustomerOrderAccess.RequiredRole)).Returns(true);
        _source.Setup(s => s.GetByCodeAsync("2026001", It.IsAny<CancellationToken>())).ReturnsAsync(new CustomerOrderRecord
        {
            Code = "2026001",
            Email = "jana@example.cz",
            StatusName = "Odesláno",
            Paid = true,
            Lines = [new CustomerOrderLine { ItemType = "product", Name = "Krém", Amount = 2 }],
        });
        _source.Setup(s => s.GetActivePackagesAsync("2026001", It.IsAny<CancellationToken>())).ReturnsAsync(
            new List<CustomerOrderPackage> { new() { TrackingNumber = "TRK1", TrackingUrl = "https://track/TRK1", ShipmentStatus = "created" } });
        _source.Setup(s => s.GetSystemHistoryAsync("2026001", It.IsAny<CancellationToken>())).ReturnsAsync(
            new List<CustomerOrderHistoryEntry>
            {
                new() { CreatedAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero), Text = "Stav: Odesláno" },
                new() { CreatedAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), Text = "Stav: Vyřizuje se" },
            });
    }

    private GetCustomerOrderHandler CreateHandler() =>
        new(_user.Object, _source.Object, NullLogger<GetCustomerOrderHandler>.Instance);

    [Fact]
    public async Task WithoutPermission_ReturnsForbidden_AndDoesNotCallShoptet()
    {
        _user.Setup(u => u.IsInRole(CustomerOrderAccess.RequiredRole)).Returns(false);

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.Forbidden);
        _source.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReturnsOrderWithTrackingAndChronologicalHistory()
    {
        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeTrue();
        var order = result.Order!;
        order.Status.Should().Be("Odesláno");
        order.IsPaid.Should().BeTrue();
        order.Items.Should().ContainSingle().Which.Quantity.Should().Be(2);
        order.Tracking.Should().ContainSingle().Which.TrackingUrl.Should().Be("https://track/TRK1");
        order.StatusHistory.Select(h => h.Text).Should().Equal("Stav: Vyřizuje se", "Stav: Odesláno");
        order.StatusHistoryTruncated.Should().BeFalse();
    }

    [Fact]
    public async Task LongHistory_KeepsOnlyMostRecentEntries_OldestFirst_AndFlagsTruncation()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var total = CustomerOrderMapper.MaxStatusHistoryEntries + 50;
        _source.Setup(s => s.GetSystemHistoryAsync("2026001", It.IsAny<CancellationToken>())).ReturnsAsync(
            Enumerable.Range(0, total)
                .Reverse()
                .Select(i => new CustomerOrderHistoryEntry { CreatedAt = start.AddHours(i), Text = $"Stav {i}" })
                .ToList());

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        var order = result.Order!;
        order.StatusHistoryTruncated.Should().BeTrue();
        order.StatusHistory.Should().HaveCount(CustomerOrderMapper.MaxStatusHistoryEntries);
        order.StatusHistory.First().Text.Should().Be($"Stav {total - CustomerOrderMapper.MaxStatusHistoryEntries}");
        order.StatusHistory.Last().Text.Should().Be($"Stav {total - 1}");
        order.StatusHistory.Select(h => h.At).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task HistoryExactlyAtLimit_IsNotFlaggedTruncated()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _source.Setup(s => s.GetSystemHistoryAsync("2026001", It.IsAny<CancellationToken>())).ReturnsAsync(
            Enumerable.Range(0, CustomerOrderMapper.MaxStatusHistoryEntries)
                .Select(i => new CustomerOrderHistoryEntry { CreatedAt = start.AddHours(i), Text = $"Stav {i}" })
                .ToList());

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.Order!.StatusHistory.Should().HaveCount(CustomerOrderMapper.MaxStatusHistoryEntries);
        result.Order.StatusHistoryTruncated.Should().BeFalse();
    }

    [Fact]
    public async Task WithMatchingEmail_ReturnsOrder()
    {
        var result = await CreateHandler().Handle(
            new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "JANA@EXAMPLE.CZ" }, default);

        result.Order.Should().NotBeNull();
    }

    [Fact]
    public async Task WithOtherEmail_ReturnsNotFound_SameAsMissingOrder()
    {
        var result = await CreateHandler().Handle(
            new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "petr@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrderNotFound);
        result.Order.Should().BeNull();
        _source.Verify(s => s.GetSystemHistoryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MissingOrder_ReturnsNotFound()
    {
        _source.Setup(s => s.GetByCodeAsync("2026999", It.IsAny<CancellationToken>())).ReturnsAsync((CustomerOrderRecord?)null);

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026999", CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrderNotFound);
    }

    [Theory]
    [InlineData("", "jana@example.cz")]
    [InlineData("../2026001", "jana@example.cz")]
    [InlineData("2026001", "not-an-email")]
    [InlineData("2026001", "*@example.cz")]
    public async Task InvalidInput_ReturnsInvalidLookup(string orderNumber, string? email)
    {
        var result = await CreateHandler().Handle(
            new GetCustomerOrderRequest { OrderNumber = orderNumber, CustomerEmail = email }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrdersInvalidLookup);
        _source.Verify(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task WithoutEmail_IsRejected_AndDoesNotCallShoptet(string? email)
    {
        var result = await CreateHandler().Handle(
            new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = email }, default);

        result.ErrorCode.Should().Be(ErrorCodes.CustomerOrdersInvalidLookup);
        result.Params!["Reason"].Should().Be(CustomerOrderLookupRules.EmailRequiredReason);
        _source.Verify(s => s.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ShipmentsFailure_StillReturnsOrderWithHistory_FlaggedTrackingUnavailable()
    {
        _source.Setup(s => s.GetActivePackagesAsync("2026001", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("503"));

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.Success.Should().BeTrue();
        result.Order!.TrackingUnavailable.Should().BeTrue();
        result.Order.StatusHistory.Should().HaveCount(2);
    }

    [Fact]
    public async Task ShoptetFailure_ReturnsShoptetApiError()
    {
        _source.Setup(s => s.GetSystemHistoryAsync("2026001", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("503"));

        var result = await CreateHandler().Handle(new GetCustomerOrderRequest { OrderNumber = "2026001", CustomerEmail = "jana@example.cz" }, default);

        result.ErrorCode.Should().Be(ErrorCodes.ShoptetApiError);
    }
}
