using Anela.Heblo.Application.Features.Catalog.Infrastructure;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.Catalog.Attributes;
using Anela.Heblo.Domain.Features.Catalog.Eshop;
using Anela.Heblo.Domain.Features.Catalog.Sales;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.Catalog.Infrastructure;

public class CatalogMergeServiceTests
{
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
    private readonly Mock<ICatalogMergeScheduler> _schedulerMock = new();
    private readonly Mock<TimeProvider> _timeProviderMock = new();
    private readonly CatalogCacheOptions _cacheOptions = new() { EnableBackgroundMerge = true };

    private (CatalogCacheStore store, CatalogMergeService service) Create()
    {
        _timeProviderMock.Setup(t => t.GetUtcNow()).Returns(DateTimeOffset.UtcNow);
        var store = new CatalogCacheStore(
            _cache,
            _timeProviderMock.Object,
            Options.Create(_cacheOptions),
            _schedulerMock.Object,
            Mock.Of<ILogger<CatalogCacheStore>>());
        var service = new CatalogMergeService(
            store,
            new BundleSalesExpander(),
            _timeProviderMock.Object,
            Mock.Of<ILogger<CatalogMergeService>>());
        return (store, service);
    }

    [Fact]
    public async Task Merge_ProductInfoPresent_TakesImageWeightAndFlagsFromProductInfo()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock>
        {
            new() { Code = "P1", Stock = 7, Location = "A1" },
        });
        store.SetEshopProductData(new List<EshopProduct>
        {
            new()
            {
                Code = "P1", ImageUrl = "variant.jpg", DefaultImageUrl = "main.jpg", WeightGrams = 250,
                Height = 1, Width = 2, Depth = 3, AtypicalShipping = true,
                Flags = new[] { new EshopProductFlag { Code = "new", Title = "NOVINKA" } },
            },
        });

        var result = await service.ExecutePriorityMergeAsync();

        var product = result.Single(p => p.ProductCode == "P1");
        product.Stock.Eshop.Should().Be(7);
        product.Location.Should().Be("A1");
        product.Image.Should().Be("variant.jpg");
        product.DefaultImage.Should().Be("main.jpg");
        product.GrossWeight.Should().Be(250);
        product.Height.Should().Be(1);
        product.Width.Should().Be(2);
        product.Depth.Should().Be(3);
        product.AtypicalShipping.Should().BeTrue();
        product.EshopFlags.Should().ContainSingle().Which.Code.Should().Be("new");
    }

    [Fact]
    public async Task Merge_EshopNamePresent_SetsEshopProductNameWithVariantAndClearsItWhenProductLeavesSweep()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Brand 30ml", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock> { new() { Code = "P1", Stock = 7, Location = "A1" } });
        store.SetEshopProductData(new List<EshopProduct>
        {
            new() { Code = "P1", Name = "Brand - krém do mrazu", VariantName = "30 ml" },
        });

        var first = await service.ExecutePriorityMergeAsync();
        var product = first.Single(p => p.ProductCode == "P1");
        product.EshopProductName.Should().Be("Brand - krém do mrazu 30 ml");
        product.EshopProductNameNormalized.Should().Contain("krem");

        store.SetEshopProductData(new List<EshopProduct>());
        var second = await service.ExecutePriorityMergeAsync();

        var cleared = second.Single(p => p.ProductCode == "P1");
        cleared.EshopProductName.Should().BeNull();
        cleared.EshopProductNameNormalized.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_StockWithoutProductInfo_KeepsStockAndLeavesInfoEmpty()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock>
        {
            new() { Code = "P1", Stock = 7, Location = "A1" },
        });
        store.SetEshopProductData(new List<EshopProduct>());

        var result = await service.ExecutePriorityMergeAsync();

        var product = result.Single(p => p.ProductCode == "P1");
        product.Stock.Eshop.Should().Be(7);
        product.Location.Should().Be("A1");
        product.Image.Should().BeNull();
        product.DefaultImage.Should().BeNull();
        product.GrossWeight.Should().BeNull();
        product.EshopFlags.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_ProductLeavesProductCache_ClearsPreviouslyMergedFlags()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock> { new() { Code = "P1", Stock = 7 } });
        store.SetEshopProductData(new List<EshopProduct>
        {
            new() { Code = "P1", Flags = new[] { new EshopProductFlag { Code = "new", Title = "NOVINKA" } } },
        });
        var first = await service.ExecutePriorityMergeAsync();
        first.Single().EshopFlags.Should().HaveCount(1);

        store.SetEshopProductData(new List<EshopProduct>());
        var second = await service.ExecutePriorityMergeAsync();

        second.Single(p => p.ProductCode == "P1").EshopFlags.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_ProductLeavesProductCache_ClearsPreviouslyMergedInfo()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock> { new() { Code = "P1", Stock = 7, Location = "A1" } });
        store.SetEshopProductData(new List<EshopProduct>
        {
            new()
            {
                Code = "P1", ImageUrl = "variant.jpg", DefaultImageUrl = "main.jpg", WeightGrams = 250,
                Height = 1, Width = 2, Depth = 3, AtypicalShipping = true,
            },
        });
        var first = await service.ExecutePriorityMergeAsync();
        first.Single().GrossWeight.Should().Be(250);

        store.SetEshopProductData(new List<EshopProduct>());
        var second = await service.ExecutePriorityMergeAsync();

        var product = second.Single(p => p.ProductCode == "P1");
        product.Stock.Eshop.Should().Be(7);
        product.Location.Should().Be("A1");
        product.Image.Should().BeNull();
        product.DefaultImage.Should().BeNull();
        product.GrossWeight.Should().BeNull();
        product.Height.Should().BeNull();
        product.Width.Should().BeNull();
        product.Depth.Should().BeNull();
        product.AtypicalShipping.Should().BeFalse();
        product.EshopFlags.Should().BeEmpty();
    }

    [Fact]
    public async Task Merge_DuplicateProductCodes_UsesFirstAndDoesNotThrow()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetEshopStockData(new List<EshopStock> { new() { Code = "P1", Stock = 7 } });
        store.SetEshopProductData(new List<EshopProduct>
        {
            new() { Code = "P1", ImageUrl = "first.jpg" },
            new() { Code = "P1", ImageUrl = "second.jpg" },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Single(p => p.ProductCode == "P1").Image.Should().Be("first.jpg");
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_WithErpStockOnly_SeedsProductsFromErpStock()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
            new() { ProductCode = "P2", ProductName = "Product 2", ProductId = 2, Stock = 10 },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Should().HaveCount(2);
        result.Should().Contain(p => p.ProductCode == "P1" && p.ProductName == "Product 1");
        store.LastMergeDateTime.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_ErpStockWithPrice_CarriesStockPriceOntoProduct()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "AKL097", ProductName = "Ethanol", ProductId = 1, Stock = 12000, Price = 0.311901m },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Single(p => p.ProductCode == "AKL097").Stock.StockPrice.Should().Be(0.311901m);
    }

    [Theory]
    [InlineData(0, 62.35)]
    [InlineData(-3, 62.35)]
    [InlineData(10, 0)]
    public async Task ExecutePriorityMergeAsync_NothingInStockOrNoPrice_LeavesStockPriceNull(decimal stock, decimal price)
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "DEZ001100", ProductName = "Dezodorant", ProductId = 1, Stock = stock, Price = price },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Single(p => p.ProductCode == "DEZ001100").Stock.StockPrice.Should().BeNull();
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_PrefixedErpProductCode_BecomesProductTypeSet()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "BAL001", ProductName = "Bundle 1", ProductId = 10, Stock = 0, ProductTypeId = (int)ProductType.Product },
            new() { ProductCode = "REG001", ProductName = "Regular 1", ProductId = 11, Stock = 0, ProductTypeId = (int)ProductType.Product },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Single(p => p.ProductCode == "BAL001").Type.Should().Be(ProductType.Set);
        result.Single(p => p.ProductCode == "REG001").Type.Should().Be(ProductType.Product);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_SecondMergePass_DoesNotMutatePreviousInstances()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });

        var firstResult = await service.ExecutePriorityMergeAsync();
        var firstProduct = firstResult.Single(p => p.ProductCode == "P1");
        var firstStock = firstProduct.Stock;
        var firstProperties = firstProduct.Properties;

        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1 Updated", ProductId = 1, Stock = 99 },
        });

        var secondResult = await service.ExecutePriorityMergeAsync();
        var secondProduct = secondResult.Single(p => p.ProductCode == "P1");

        // Previously captured instance must remain exactly as it was after the first pass.
        firstProduct.Stock.Erp.Should().Be(5);
        firstProduct.ProductName.Should().Be("Product 1");

        // The second pass reflects the new source data.
        secondProduct.Stock.Erp.Should().Be(99);
        secondProduct.ProductName.Should().Be("Product 1 Updated");

        // Nothing is shared between the two generations.
        secondProduct.Should().NotBeSameAs(firstProduct);
        secondProduct.Stock.Should().NotBeSameAs(firstStock);
        secondProduct.Properties.Should().NotBeSameAs(firstProperties);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_ProductMissingFromAttributesMapOnSubsequentPass_KeepsPreviousAttributeValues()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetCatalogAttributesData(new List<CatalogAttributes>
        {
            new() { ProductCode = "P1", OptimalStockDays = 7, StockMin = 3 },
        });

        var firstResult = await service.ExecutePriorityMergeAsync();
        firstResult.Single(p => p.ProductCode == "P1").Properties.OptimalStockDaysSetup.Should().Be(7);

        // Second pass: the attributes source no longer has an entry for this product.
        store.SetCatalogAttributesData(new List<CatalogAttributes>());

        var secondResult = await service.ExecutePriorityMergeAsync();
        var secondProduct = secondResult.Single(p => p.ProductCode == "P1");

        secondProduct.Properties.OptimalStockDaysSetup.Should().Be(7);
        secondProduct.Properties.StockMinSetup.Should().Be(3);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_SalesHistoryChangesBetweenPasses_SummaryInstanceIsIsolated()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetSalesData(new List<CatalogSaleRecord>
        {
            new() { ProductCode = "P1", Date = new DateTime(2026, 1, 15), SumB2B = 100, AmountB2B = 1 },
        });

        var firstResult = await service.ExecutePriorityMergeAsync();
        var firstProduct = firstResult.Single(p => p.ProductCode == "P1");
        var firstSummary = firstProduct.SaleHistorySummary;
        firstSummary.MonthlyData.Should().ContainKey("2026-01");

        store.SetSalesData(new List<CatalogSaleRecord>
        {
            new() { ProductCode = "P1", Date = new DateTime(2026, 2, 20), SumB2B = 200, AmountB2B = 2 },
        });

        var secondResult = await service.ExecutePriorityMergeAsync();
        var secondProduct = secondResult.Single(p => p.ProductCode == "P1");

        // The instance captured after pass 1 must not be corrupted by pass 2's history update.
        firstSummary.MonthlyData.Should().ContainKey("2026-01").And.NotContainKey("2026-02");

        secondProduct.SaleHistorySummary.MonthlyData.Should().ContainKey("2026-02").And.NotContainKey("2026-01");
        secondProduct.SaleHistorySummary.Should().NotBeSameAs(firstSummary);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_ManufactureDifficultySettingsChange_PreviousInstanceUnaffected()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetManufactureDifficultySettingsData(new Dictionary<string, List<ManufactureDifficultySetting>>
        {
            ["P1"] = new List<ManufactureDifficultySetting>
            {
                new() { ProductCode = "P1", DifficultyValue = 3 },
            },
        });

        var firstResult = await service.ExecutePriorityMergeAsync();
        var firstProduct = firstResult.Single(p => p.ProductCode == "P1");
        var firstSettings = firstProduct.ManufactureDifficultySettings;
        firstProduct.ManufactureDifficulty.Should().Be(3);

        store.SetManufactureDifficultySettingsData(new Dictionary<string, List<ManufactureDifficultySetting>>
        {
            ["P1"] = new List<ManufactureDifficultySetting>
            {
                new() { ProductCode = "P1", DifficultyValue = 9 },
            },
        });

        var secondResult = await service.ExecutePriorityMergeAsync();
        var secondProduct = secondResult.Single(p => p.ProductCode == "P1");

        firstProduct.ManufactureDifficulty.Should().Be(3);
        secondProduct.ManufactureDifficulty.Should().Be(9);
        secondProduct.ManufactureDifficultySettings.Should().NotBeSameAs(firstSettings);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_StockTakingHistoryMissingFromSubsequentPass_CarriesForwardOnANewListInstance()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });
        store.SetStockTakingData(new List<StockTakingRecord>
        {
            new() { Code = "P1", Type = StockTakingType.Erp, AmountNew = 5, Date = new DateTime(2026, 1, 1) },
        });

        var firstResult = await service.ExecutePriorityMergeAsync();
        var firstProduct = firstResult.Single(p => p.ProductCode == "P1");
        firstProduct.StockTakingHistory.Should().HaveCount(1);
        var firstHistoryList = firstProduct.StockTakingHistory;

        // Second pass: no stock-taking source data at all for this product.
        store.SetStockTakingData(new List<StockTakingRecord>());

        var secondResult = await service.ExecutePriorityMergeAsync();
        var secondProduct = secondResult.Single(p => p.ProductCode == "P1");

        secondProduct.StockTakingHistory.Should().HaveCount(1);
        secondProduct.StockTakingHistory.Should().NotBeSameAs(firstHistoryList);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_AfterCacheSwap_StaleGenerationIsIsolatedFromNextMergePass()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1", ProductId = 1, Stock = 5 },
        });

        await service.ExecutePriorityMergeAsync();
        var currentAfterFirstPass = store.TryGetCurrent()!.Single();

        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "P1", ProductName = "Product 1 Updated", ProductId = 1, Stock = 99 },
        });

        await service.ExecutePriorityMergeAsync();
        var staleAfterSecondPass = store.TryGetStale()!.Single();
        var currentAfterSecondPass = store.TryGetCurrent()!.Single();

        // The first pass's instance was promoted to Stale untouched...
        staleAfterSecondPass.Should().BeSameAs(currentAfterFirstPass);
        staleAfterSecondPass.Stock.Erp.Should().Be(5);

        // ...and shares nothing with the instance the second pass produced.
        staleAfterSecondPass.Should().NotBeSameAs(currentAfterSecondPass);
        staleAfterSecondPass.Stock.Should().NotBeSameAs(currentAfterSecondPass.Stock);
        currentAfterSecondPass.Stock.Erp.Should().Be(99);
    }

    private static void SeedBundleSale(CatalogCacheStore store)
    {
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "BAL001", ProductName = "Balíček", ProductId = 1, ProductTypeId = (int)ProductType.Product },
            new() { ProductCode = "KRM001", ProductName = "Krém",    ProductId = 2, ProductTypeId = (int)ProductType.Product },
        });
        store.SetSalesData(new List<CatalogSaleRecord>
        {
            new()
            {
                Date = new DateTime(2026, 8, 20),
                ProductCode = "BAL001",
                ProductName = "Balíček",
                AmountB2C = 5,
                AmountTotal = 5,
                SumB2C = 2500,
                SumTotal = 2500,
            },
        });
        store.SetSetPartsData(new List<CatalogSetPart>
        {
            new() { SetCode = "BAL001", ComponentCode = "KRM001", ComponentName = "Krém", Amount = 2 },
        });
    }

    [Fact]
    public async Task Merge_AddsBundleQuantitiesToComponentSalesHistory()
    {
        // Arrange
        var (store, service) = Create();
        SeedBundleSale(store);

        // Act
        var result = await service.ExecutePriorityMergeAsync();

        // Assert
        var component = result.Single(p => p.ProductCode == "KRM001");
        component.GetTotalSold(new DateTime(2026, 8, 1), new DateTime(2026, 8, 31))
            .Should().Be(10);
    }

    [Fact]
    public async Task Merge_DoesNotAddRevenueToComponentFromBundleSale()
    {
        // Arrange
        var (store, service) = Create();
        SeedBundleSale(store);

        // Act
        var result = await service.ExecutePriorityMergeAsync();

        // Assert
        result.Single(p => p.ProductCode == "KRM001")
            .SaleHistorySummary.MonthlyData["2026-08"].TotalB2C.Should().Be(0);
        result.Single(p => p.ProductCode == "BAL001")
            .SaleHistorySummary.MonthlyData["2026-08"].TotalB2C.Should().Be(2500);
    }

    [Fact]
    public async Task ExecutePriorityMergeAsync_ErpStockWithNameSuffix_CarriesSuffixOntoProduct()
    {
        var (store, service) = Create();
        store.SetErpStockData(new List<ErpStock>
        {
            new() { ProductCode = "AKL124", ProductName = "Acmella In-Tense extrakt", ProductNameSuffix = "Gatuline Expression AF", ProductId = 1, Stock = 5 },
        });

        var result = await service.ExecutePriorityMergeAsync();

        result.Should().ContainSingle().Which.ProductNameSuffix.Should().Be("Gatuline Expression AF");
    }
}
