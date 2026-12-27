using Anela.Heblo.Application.Features.Catalog.UseCases.GetTerminalProductCard;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;

namespace Anela.Heblo.Tests.Features.Catalog;

public class GetTerminalProductCardHandlerTests
{
    private readonly Mock<ICatalogRepository> _repo = new();
    private readonly GetTerminalProductCardHandler _handler;

    public GetTerminalProductCardHandlerTests()
    {
        _handler = new GetTerminalProductCardHandler(_repo.Object, Mock.Of<ILogger<GetTerminalProductCardHandler>>());
    }

    private static CatalogAggregate Product() => new()
    {
        Id = "KRE005015",
        ProductName = "Krém 15 ml",
        Image = "https://img/x.jpg",
        Stock = new StockData
        {
            PrimaryStockSource = StockSource.Erp,
            Erp = 12,
            Eshop = 10,
            Transport = 3,
            Manufactured = 100,
            Reserve = 7,
            Quarantine = 2,
        },
        StockTakingHistory = new List<StockTakingRecord>
        {
            new() { Date = new DateTime(2026, 12, 1) },
            new() { Date = new DateTime(2026, 12, 20) },
        },
    };

    [Fact]
    public async Task Handle_KnownCode_ReturnsWarehouseStockNotAvailable()
    {
        _repo.Setup(r => r.GetByIdAsync("KRE005015", It.IsAny<CancellationToken>())).ReturnsAsync(Product());

        var result = await _handler.Handle(new GetTerminalProductCardRequest { Code = " KRE005015 " }, default);

        result.Success.Should().BeTrue();
        result.ProductCode.Should().Be("KRE005015");
        result.WarehouseStock.Should().Be(12);   // Erp, not Available (115)
        result.EshopStock.Should().Be(10);
        result.Reserve.Should().Be(7);
        result.Transport.Should().Be(3);
        result.Quarantine.Should().Be(2);
        result.LastStockTaking.Should().Be(new DateTime(2026, 12, 20));
    }

    [Fact]
    public async Task Handle_UrlCarryingCode_ResolvesProduct()
    {
        _repo.Setup(r => r.GetByIdAsync("KRE005015", It.IsAny<CancellationToken>())).ReturnsAsync(Product());

        var result = await _handler.Handle(
            new GetTerminalProductCardRequest { Code = "https://heblo.example/p/KRE005015" }, default);

        result.Success.Should().BeTrue();
        result.ProductCode.Should().Be("KRE005015");
    }

    [Fact]
    public async Task Handle_LowercaseCode_FallsBackToCaseInsensitiveMatch()
    {
        _repo.Setup(r => r.GetByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((CatalogAggregate?)null);
        _repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { Product() });

        var result = await _handler.Handle(new GetTerminalProductCardRequest { Code = "kre005015" }, default);

        result.Success.Should().BeTrue();
        result.ProductCode.Should().Be("KRE005015");
    }

    [Fact]
    public async Task Handle_UnknownCode_ReturnsProductNotFound()
    {
        _repo.Setup(r => r.GetByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((CatalogAggregate?)null);
        _repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<CatalogAggregate>());

        var result = await _handler.Handle(new GetTerminalProductCardRequest { Code = "NOPE" }, default);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.ProductNotFound);
        result.Params.Should().ContainKey("productCode");
    }

    [Fact]
    public async Task Handle_EmptyCode_ReturnsRequiredFieldMissing()
    {
        var result = await _handler.Handle(new GetTerminalProductCardRequest { Code = "  " }, default);

        result.ErrorCode.Should().Be(ErrorCodes.RequiredFieldMissing);
    }

    [Theory]
    [InlineData("KRE005015", "KRE005015")]
    [InlineData("  KRE005015\n", "KRE005015")]
    [InlineData("https://x.cz/p/KRE005015", "KRE005015")]
    [InlineData("https://x.cz/p/KRE005015/", "KRE005015")]
    [InlineData("https://x.cz/scan?code=KRE005015&x=1", "KRE005015")]
    [InlineData("https://x.cz/scan?productCode=KRE%20005", "KRE 005")]
    public void ExtractCode_HandlesPlainAndUrlValues(string scanned, string expected)
    {
        GetTerminalProductCardHandler.ExtractCode(scanned).Should().Be(expected);
    }
}
