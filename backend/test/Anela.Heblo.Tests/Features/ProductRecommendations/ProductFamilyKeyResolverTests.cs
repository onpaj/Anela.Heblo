using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

public class ProductFamilyKeyResolverTests
{
    private readonly Mock<ICatalogRepository> _catalog = new();

    private ProductFamilyKeyResolver Create() => new(_catalog.Object);

    private void SetupProduct(string code, ProductType type) =>
        _catalog.Setup(x => x.GetByIdAsync(code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CatalogAggregate { ProductCode = code, Type = type });

    [Fact]
    public async Task Resolve_Product_ReturnsFamily()
    {
        SetupProduct("AKL001030", ProductType.Product);

        var result = await Create().ResolveAsync("AKL001030", CancellationToken.None);

        result.Error.Should().BeNull();
        result.ProductKey.Should().Be("AKL001");
    }

    [Fact]
    public async Task Resolve_Goods_ReturnsFamily()
    {
        SetupProduct("AKL001030", ProductType.Goods);

        var result = await Create().ResolveAsync("AKL001030", CancellationToken.None);

        result.ProductKey.Should().Be("AKL001");
    }

    [Fact]
    public async Task Resolve_ShortCode_ReturnsWholeCodeUpper()
    {
        SetupProduct("ab1", ProductType.Goods);

        var result = await Create().ResolveAsync("ab1", CancellationToken.None);

        result.ProductKey.Should().Be("AB1");
    }

    [Fact]
    public async Task Resolve_FamilyEndingWithSpace_ReturnsTrimmedKeyMatchingStoredKey()
    {
        SetupProduct("AB123 X", ProductType.Product);

        var result = await Create().ResolveAsync("AB123 X", CancellationToken.None);

        result.ProductKey.Should().Be("AB123");
    }

    [Theory]
    [InlineData(ProductType.Material)]
    [InlineData(ProductType.Set)]
    [InlineData(ProductType.SemiProduct)]
    public async Task Resolve_UnsupportedType_ReturnsTypeNotSupported(ProductType type)
    {
        SetupProduct("AKL001030", type);

        var result = await Create().ResolveAsync("AKL001030", CancellationToken.None);

        result.ProductKey.Should().BeNull();
        result.Error.Should().Be(ErrorCodes.ProductRecommendationProductTypeNotSupported);
    }

    [Fact]
    public async Task Resolve_UnknownProduct_ReturnsProductNotFound()
    {
        _catalog.Setup(x => x.GetByIdAsync("NOPE", It.IsAny<CancellationToken>()))
            .ReturnsAsync((CatalogAggregate?)null);

        var result = await Create().ResolveAsync("NOPE", CancellationToken.None);

        result.Error.Should().Be(ErrorCodes.ProductRecommendationProductNotFound);
    }

    [Fact]
    public async Task Resolve_BlankCode_ReturnsProductNotFound()
    {
        var result = await Create().ResolveAsync("  ", CancellationToken.None);

        result.Error.Should().Be(ErrorCodes.ProductRecommendationProductNotFound);
    }
}
