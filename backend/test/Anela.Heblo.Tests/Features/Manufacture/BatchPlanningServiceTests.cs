using Anela.Heblo.Application.Common.TimePeriods;
using Anela.Heblo.Application.Features.Manufacture.Contracts;
using Anela.Heblo.Application.Features.Manufacture.Services;
using Anela.Heblo.Application.Features.Manufacture.UseCases.CalculateBatchPlan;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using Anela.Heblo.Domain.Features.Manufacture;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.Manufacture;

public class BatchPlanningServiceTests
{
    private readonly Mock<IManufactureCatalogSource> _catalogRepositoryMock;
    private readonly Mock<IManufactureClient> _manufactureClientMock;
    private readonly Mock<IBatchDistributionCalculator> _batchDistributionCalculatorMock;
    private readonly Mock<ILogger<BatchPlanningService>> _loggerMock;
    private readonly IConsumptionRateCalculator _consumptionRateCalculator;
    private readonly BatchPlanningService _service;

    private static readonly IReadOnlyList<DateRange> DefaultRanges =
        new[] { new DateRange(DateTime.Now.AddDays(-30), DateTime.Now) };

    public BatchPlanningServiceTests()
    {
        _catalogRepositoryMock = new Mock<IManufactureCatalogSource>();
        _manufactureClientMock = new Mock<IManufactureClient>();
        _batchDistributionCalculatorMock = new Mock<IBatchDistributionCalculator>();
        _loggerMock = new Mock<ILogger<BatchPlanningService>>();
        _consumptionRateCalculator = new ConsumptionRateCalculator(NullLogger<ConsumptionRateCalculator>.Instance);
        _service = new BatchPlanningService(
            _catalogRepositoryMock.Object,
            _manufactureClientMock.Object,
            _batchDistributionCalculatorMock.Object,
            _consumptionRateCalculator,
            _loggerMock.Object);
    }

    [Fact]
    public async Task CalculateBatchPlan_SemiproductNotFound_ReturnsErrorResponse()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "NONEXISTENT",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        _catalogRepositoryMock.Setup(x => x.GetByIdAsync("NONEXISTENT", It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductCatalogSnapshot)null);

        // Act
        var response = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.False(response.Success);
        Assert.Equal(ErrorCodes.SemiproductNotFound, response.ErrorCode);
        Assert.Equal("NONEXISTENT", response.Params!["ProductCode"]);
    }

    [Fact]
    public async Task CalculateBatchPlan_NoProductsUsingIngredientsFound_ReturnsErrorResponse()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);

        _catalogRepositoryMock.Setup(x => x.GetByIdAsync("SEMI001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(semiproduct);

        _manufactureClientMock.Setup(x => x.FindByIngredientAsync("SEMI001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ManufactureTemplate>());

        // Act
        var response = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.False(response.Success);
        Assert.Equal(ErrorCodes.NoProductsForSemiproduct, response.ErrorCode);
        Assert.Equal("SEMI001", response.Params!["ProductCode"]);
    }

    [Fact]
    public async Task CalculateBatchPlan_SinglePhaseProductNotFound_ReturnsProductNotFound()
    {
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "NONEXISTENT",
            ManufactureType = ManufactureType.SinglePhase,
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        _catalogRepositoryMock.Setup(x => x.GetByIdAsync("NONEXISTENT", It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductCatalogSnapshot)null);

        var response = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(ErrorCodes.ProductNotFound, response.ErrorCode);
        Assert.Equal("NONEXISTENT", response.Params!["ProductCode"]);
    }

    [Fact]
    public async Task CalculateBatchPlan_FlagsOnlyNdProductsInProductSizes()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.5,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var defaultProducts = CreateProducts();
        var first = defaultProducts[0];
        var products = new List<ProductCatalogSnapshot>
        {
            new ProductCatalogSnapshot
            {
                ProductCode = first.ProductCode,
                ProductName = first.ProductName,
                Stock = first.Stock,
                NetWeight = first.NetWeight,
                MinimalManufactureQuantity = first.MinimalManufactureQuantity,
                SalesHistory = first.SalesHistory,
                Properties = new ProductPropertiesSnapshot { IsNd = true }
            },
            defaultProducts[1]
        };

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.True(result.ProductSizes.First(p => p.ProductCode == "PROD001").IsNd);
        Assert.False(result.ProductSizes.First(p => p.ProductCode == "PROD002").IsNd);
    }

    [Fact]
    public async Task CalculateBatchPlan_MMQMultiplierMode_CalculatesCorrectly()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.5,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("SEMI001", result.Semiproduct.ProductCode);
        Assert.Equal(1500, result.TotalVolumeAvailable); // MMQ (1000) * Multiplier (1.5) = 1500
        Assert.Equal(BatchPlanControlMode.MmqMultiplier, result.Summary.UsedControlMode);
        Assert.Equal(1.5, result.Summary.EffectiveMmqMultiplier);
        Assert.Equal(2, result.ProductSizes.Count);

        // Check that products are optimized (quantities will be determined by BatchDistributionCalculator)
        var product1 = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(product1.WasOptimized);
    }

    [Fact]
    public async Task CalculateBatchPlan_TotalWeightMode_CalculatesCorrectly()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.TotalWeight,
            TotalWeightToUse = 500,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(BatchPlanControlMode.TotalWeight, result.Summary.UsedControlMode);
        Assert.True(result.Summary.TotalVolumeUsed <= 500);
        Assert.Equal(500, result.Summary.ActualTotalWeight);
    }

    [Fact]
    public async Task CalculateBatchPlan_TargetCoverageMode_CalculatesCorrectly()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.TargetDaysCoverage,
            TargetDaysCoverage = 30,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(BatchPlanControlMode.TargetDaysCoverage, result.Summary.UsedControlMode);
        Assert.Equal(30, result.TargetDaysCoverage);
    }

    [Fact]
    public async Task CalculateBatchPlan_WithFixedProducts_RespectConstraints()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            ProductConstraints = new List<ProductSizeConstraint>
            {
                new ProductSizeConstraint { ProductCode = "PROD001", IsFixed = true, FixedQuantity = 100 }
            }
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(1, result.Summary.FixedProductsCount);
        Assert.Equal(1, result.Summary.OptimizedProductsCount);

        var fixedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(fixedProduct.IsFixed);
        Assert.Equal(100, fixedProduct.RecommendedUnitsToProduceHumanReadable);
        Assert.False(fixedProduct.WasOptimized);
    }

    [Fact]
    public async Task CalculateBatchPlan_FixedProductsExceedAvailableVolume_ReturnsErrorWithData()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            ProductConstraints = new List<ProductSizeConstraint>
            {
                new ProductSizeConstraint { ProductCode = "PROD001", IsFixed = true, FixedQuantity = 200 }, // Requires 200 * 50 = 10,000g
                new ProductSizeConstraint { ProductCode = "PROD002", IsFixed = true, FixedQuantity = 100 }  // Requires 100 * 25 = 2,500g
                // Total: 12,500g required, but only 1,000g available
            }
        };

        var semiproduct = CreateSemiproductWithNetWeight("SEMI001", 1000); // Only 1000g available
        var templates = CreateManufactureTemplatesWithNetWeight();
        var products = CreateProductsWithNetWeight();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.False(result.Success); // Should indicate error
        Assert.Equal(ErrorCodes.FixedProductsExceedAvailableVolume, result.ErrorCode);

        // Should have error parameters
        Assert.NotNull(result.Params);
        Assert.True(result.Params.ContainsKey("volumeUsedByFixed"));
        Assert.True(result.Params.ContainsKey("availableVolume"));
        Assert.True(result.Params.ContainsKey("deficit"));
        Assert.Equal("1000.00", result.Params["availableVolume"]);
        Assert.Equal("12500.00", result.Params["volumeUsedByFixed"]);
        Assert.Equal("11500.00", result.Params["deficit"]);

        // Should still return data for UI display
        Assert.NotNull(result.ProductSizes);
        Assert.Equal(2, result.ProductSizes.Count);
        Assert.NotNull(result.Summary);
        Assert.NotNull(result.Semiproduct);

        // Fixed products should have their fixed quantities set
        var fixedProduct1 = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(fixedProduct1.IsFixed);
        Assert.Equal(200, fixedProduct1.RecommendedUnitsToProduceHumanReadable);
        Assert.Equal(200, fixedProduct1.UserFixedQuantity);
        Assert.Equal(10000, fixedProduct1.TotalVolumeRequired); // 200 * 50g

        var fixedProduct2 = result.ProductSizes.First(p => p.ProductCode == "PROD002");
        Assert.True(fixedProduct2.IsFixed);
        Assert.Equal(100, fixedProduct2.RecommendedUnitsToProduceHumanReadable);
        Assert.Equal(100, fixedProduct2.UserFixedQuantity);
        Assert.Equal(2500, fixedProduct2.TotalVolumeRequired); // 100 * 25g
    }

    [Fact]
    public async Task CalculateBatchPlan_FixedProductsWithinLimits_Succeeds()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            ProductConstraints = new List<ProductSizeConstraint>
            {
                new ProductSizeConstraint { ProductCode = "PROD001", IsFixed = true, FixedQuantity = 10 }, // Requires 10 * 50 = 500g
                new ProductSizeConstraint { ProductCode = "PROD002", IsFixed = true, FixedQuantity = 5 }   // Requires 5 * 25 = 125g
                // Total: 625g required, 1000g available, 375g remaining for flexible products
            }
        };

        var semiproduct = CreateSemiproductWithNetWeight("SEMI001", 1000); // 1000g available
        var templates = CreateManufactureTemplatesWithNetWeight();
        var products = CreateProductsWithNetWeight();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success); // Should succeed
        Assert.Null(result.ErrorCode); // No error

        // Should have 2 fixed products  
        Assert.Equal(2, result.Summary.FixedProductsCount);
        Assert.Equal(0, result.Summary.OptimizedProductsCount); // No flexible products in this test

        var fixedProduct1 = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(fixedProduct1.IsFixed);
        Assert.Equal(10, fixedProduct1.RecommendedUnitsToProduceHumanReadable);
        Assert.Equal(500, fixedProduct1.TotalVolumeRequired);

        var fixedProduct2 = result.ProductSizes.First(p => p.ProductCode == "PROD002");
        Assert.True(fixedProduct2.IsFixed);
        Assert.Equal(5, fixedProduct2.RecommendedUnitsToProduceHumanReadable);
        Assert.Equal(125, fixedProduct2.TotalVolumeRequired);
    }

    [Fact]
    public async Task CalculateBatchPlan_WithDirectSemiproductAmount_ReducesVolumeForVariants()
    {
        // Arrange: MMQ=1000, multiplier=1.5 → total volume=1500g; direct amount=200g → variants get 1300g
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.5,
            DirectSemiproductAmount = 200,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        // Volume available for product variants must be reduced by the direct amount
        Assert.Equal(1300, result.TotalVolumeAvailable); // 1500 - 200 = 1300
        Assert.Equal(200, result.DirectSemiproductAmount);
        // Total volume used by variants must not exceed the reduced available volume
        Assert.True(result.TotalVolumeUsed <= 1300);
    }

    [Fact]
    public async Task CalculateBatchPlan_MultipleRanges_UsesSumOfSalesAcrossAllRanges()
    {
        // Arrange: simulate Q9M-style two ranges. Product sells 2 units/day in range A (30 days)
        // and 1 unit/day in range B (30 days). Combined daily rate must equal
        // (2*30 + 1*30) / (30 + 30) = 1.5 units/day — confirming sales sum across both ranges
        // rather than only the primary range (which would give 2.0 or 1.0).
        var rangeAFrom = DateTime.Now.AddDays(-365);
        var rangeATo = rangeAFrom.AddDays(30);
        var rangeBFrom = DateTime.Now.AddDays(-30);
        var rangeBTo = DateTime.Now;
        var ranges = new[]
        {
            new DateRange(rangeAFrom, rangeATo),
            new DateRange(rangeBFrom, rangeBTo)
        };

        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.TargetDaysCoverage,
            TargetDaysCoverage = 30
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var prod1 = new ProductCatalogSnapshot
        {
            ProductCode = "PROD001",
            ProductName = "Product 1",
            Stock = new ProductStockSnapshot { Erp = 50 },
            NetWeight = 10.0,
            MinimalManufactureQuantity = 10,
            SalesHistory = CreateSalesAcrossRanges(rangeAFrom, 30, 2.0, rangeBFrom, 30, 1.0)
        };
        var prod2 = new ProductCatalogSnapshot
        {
            ProductCode = "PROD002",
            ProductName = "Product 2",
            Stock = new ProductStockSnapshot { Erp = 25 },
            NetWeight = 5.0,
            MinimalManufactureQuantity = 20,
            SalesHistory = CreateSalesHistory(1)
        };

        SetupRepositoryMocks(semiproduct, templates, new List<ProductCatalogSnapshot> { prod1, prod2 });

        // Act
        var result = await _service.CalculateBatchPlan(request, ranges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        var item = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        // Expected daily rate: (2*30 + 1*30) / (30 + 30) = 1.5 (Math.Round to 2 decimals)
        Assert.Equal(1.5, item.DailySalesRate, 2);
    }

    private static List<ProductSalesRecordSnapshot> CreateSalesAcrossRanges(
        DateTime range1From, int range1Days, double range1Daily,
        DateTime range2From, int range2Days, double range2Daily)
    {
        var sales = new List<ProductSalesRecordSnapshot>();
        for (int i = 0; i < range1Days; i++)
        {
            sales.Add(new ProductSalesRecordSnapshot
            {
                Date = range1From.AddDays(i),
                AmountB2B = range1Daily / 2,
                AmountB2C = range1Daily / 2
            });
        }
        for (int i = 0; i < range2Days; i++)
        {
            sales.Add(new ProductSalesRecordSnapshot
            {
                Date = range2From.AddDays(i),
                AmountB2B = range2Daily / 2,
                AmountB2C = range2Daily / 2
            });
        }
        return sales;
    }

    [Fact]
    public async Task CalculateBatchPlan_WithoutDirectSemiproductAmount_EchosZeroOnResponse()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.5,
            DirectSemiproductAmount = null,
            FromDate = DateTime.Now.AddDays(-30),
            ToDate = DateTime.Now
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(0, result.DirectSemiproductAmount);
        Assert.Equal(1500, result.TotalVolumeAvailable); // Full volume, nothing reserved
    }

    [Fact]
    public async Task CalculateBatchPlan_ProductWithPlannedManufacture_ExposesPlannedQuantityOnItem()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();
        ReplaceStock(products, "PROD001", planned: 40);

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        var plannedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.Equal(40, plannedProduct.PlannedQuantity);
        Assert.Equal(50, plannedProduct.CurrentStock); // Physical stock stays untouched

        var unplannedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD002");
        Assert.Equal(0, unplannedProduct.PlannedQuantity);
    }

    [Fact]
    public async Task CalculateBatchPlan_ProductWithPlannedManufacture_IncludesPlannedInCurrentDaysCoverage()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();
        ReplaceStock(products, "PROD001", planned: 40);

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        var plannedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        var coverageFromStockAlone = plannedProduct.CurrentStock / plannedProduct.DailySalesRate;
        var expectedCoverage = (plannedProduct.CurrentStock + plannedProduct.PlannedQuantity) / plannedProduct.DailySalesRate;

        Assert.Equal(expectedCoverage, plannedProduct.CurrentDaysCoverage, 6);
        Assert.True(plannedProduct.CurrentDaysCoverage > coverageFromStockAlone);
    }

    [Fact]
    public async Task CalculateBatchPlan_ProductWithoutPlannedManufacture_KeepsCoverageBasedOnStockAlone()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        var product = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.Equal(0, product.PlannedQuantity);
        Assert.Equal(product.CurrentStock / product.DailySalesRate, product.CurrentDaysCoverage, 6);
    }

    [Fact]
    public async Task CalculateBatchPlan_ProductWithPlannedManufacture_PassesStockPlusPlannedToDistributionCalculator()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();
        ReplaceStock(products, "PROD001", planned: 40);

        SetupRepositoryMocks(semiproduct, templates, products);

        ProductBatch? capturedBatch = null;
        _batchDistributionCalculatorMock
            .Setup(x => x.OptimizeBatch(It.IsAny<ProductBatch>(), It.IsAny<bool>()))
            .Callback<ProductBatch, bool>((batch, _) => capturedBatch = batch);

        // Act
        await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        Assert.NotNull(capturedBatch);
        var plannedVariant = capturedBatch!.Variants.First(v => v.ProductCode == "PROD001");
        Assert.Equal(90, plannedVariant.EffectiveStock); // stock 50 + planned 40

        var unplannedVariant = capturedBatch.Variants.First(v => v.ProductCode == "PROD002");
        Assert.Equal(25, unplannedVariant.EffectiveStock); // stock 25 + planned 0
    }

    [Fact]
    public async Task CalculateBatchPlan_OptimizedProductWithPlannedManufacture_IncludesPlannedInFutureStock()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();
        ReplaceStock(products, "PROD001", planned: 40);

        SetupRepositoryMocks(semiproduct, templates, products);

        _batchDistributionCalculatorMock
            .Setup(x => x.OptimizeBatch(It.IsAny<ProductBatch>(), It.IsAny<bool>()))
            .Callback<ProductBatch, bool>((batch, _) =>
            {
                foreach (var variant in batch.Variants)
                {
                    variant.SuggestedAmount = 10;
                }
            });

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        // PROD001: stock 50 + planned 40 + produced 10 = 100
        var plannedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(plannedProduct.WasOptimized);
        Assert.Equal(100, plannedProduct.FutureStock);
        Assert.Equal(plannedProduct.FutureStock / plannedProduct.DailySalesRate, plannedProduct.FutureDaysCoverage, 6);
    }

    [Fact]
    public async Task CalculateBatchPlan_FixedProductWithPlannedManufacture_IncludesPlannedInFutureStock()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            ProductConstraints = new List<ProductSizeConstraint>
            {
                new ProductSizeConstraint { ProductCode = "PROD001", IsFixed = true, FixedQuantity = 10 }
            }
        };

        var semiproduct = CreateSemiproduct("SEMI001", 1000);
        var templates = CreateManufactureTemplates();
        var products = CreateProducts();
        ReplaceStock(products, "PROD001", planned: 40);

        SetupRepositoryMocks(semiproduct, templates, products);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        // PROD001: stock 50 + planned 40 + fixed 10 = 100
        var fixedProduct = result.ProductSizes.First(p => p.ProductCode == "PROD001");
        Assert.True(fixedProduct.IsFixed);
        Assert.Equal(100, fixedProduct.FutureStock);
        Assert.Equal(fixedProduct.FutureStock / fixedProduct.DailySalesRate, fixedProduct.FutureDaysCoverage, 6);
    }

    [Fact]
    public async Task CalculateBatchPlan_SinglePhaseWithPlannedManufacture_IncludesPlannedInStockFigures()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "PROD001",
            ManufactureType = ManufactureType.SinglePhase,
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var product = WithPlanned(CreateProducts().First(p => p.ProductCode == "PROD001"), 40);

        _catalogRepositoryMock.Setup(x => x.GetByIdAsync("PROD001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        var result = await _service.CalculateBatchPlan(request, DefaultRanges, CancellationToken.None);

        // Assert
        var item = Assert.Single(result.ProductSizes);
        Assert.Equal(40, item.PlannedQuantity);
        Assert.Equal(50, item.CurrentStock);
        Assert.Equal((item.CurrentStock + item.PlannedQuantity) / item.DailySalesRate, item.CurrentDaysCoverage, 6);
        // MMQ 10 * multiplier 1.0 = 10 units produced => 50 + 40 + 10 = 100
        Assert.Equal(100, item.FutureStock);
        Assert.Equal(item.FutureStock / item.DailySalesRate, item.FutureDaysCoverage, 6);
    }

    private ProductCatalogSnapshot CreateSemiproduct(string code, double stock)
    {
        return new ProductCatalogSnapshot
        {
            ProductCode = code,
            ProductName = $"Semiproduct {code}",
            Stock = new ProductStockSnapshot { Erp = (decimal)stock },
            MinimalManufactureQuantity = 1000 // Set MMQ to enable volume calculation
        };
    }

    private List<ManufactureTemplate> CreateManufactureTemplates()
    {
        return new List<ManufactureTemplate>
        {
            new ManufactureTemplate
            {
                ProductCode = "PROD001",
                ProductName = "Product 1",
                Amount = 100.0,
                Ingredients = new List<Ingredient>
                {
                    new Ingredient { ProductCode = "SEMI001", ProductName = "Semiproduct", Amount = 10.0 }
                }
            },
            new ManufactureTemplate
            {
                ProductCode = "PROD002",
                ProductName = "Product 2",
                Amount = 50.0,
                Ingredients = new List<Ingredient>
                {
                    new Ingredient { ProductCode = "SEMI001", ProductName = "Semiproduct", Amount = 5.0 }
                }
            }
        };
    }

    private static ProductCatalogSnapshot WithPlanned(ProductCatalogSnapshot source, decimal planned) => new()
    {
        ProductCode = source.ProductCode,
        ProductName = source.ProductName,
        ProductNameNormalized = source.ProductNameNormalized,
        Type = source.Type,
        MinimalManufactureQuantity = source.MinimalManufactureQuantity,
        NetWeight = source.NetWeight,
        HasLots = source.HasLots,
        ManufactureDifficulty = source.ManufactureDifficulty,
        Stock = new ProductStockSnapshot
        {
            Eshop = source.Stock.Eshop,
            Erp = source.Stock.Erp,
            Transport = source.Stock.Transport,
            Manufactured = source.Stock.Manufactured,
            Reserve = source.Stock.Reserve,
            Quarantine = source.Stock.Quarantine,
            Ordered = source.Stock.Ordered,
            Planned = planned,
            PrimaryStockSource = source.Stock.PrimaryStockSource,
        },
        Properties = source.Properties,
        SalesHistory = source.SalesHistory,
        ConsumedHistory = source.ConsumedHistory,
        ManufactureHistory = source.ManufactureHistory,
        StockTakingHistory = source.StockTakingHistory,
    };

    private static void ReplaceStock(List<ProductCatalogSnapshot> products, string code, decimal planned)
    {
        var index = products.FindIndex(p => p.ProductCode == code);
        products[index] = WithPlanned(products[index], planned);
    }

    private List<ProductCatalogSnapshot> CreateProducts()
    {
        return new List<ProductCatalogSnapshot>
        {
            new ProductCatalogSnapshot
            {
                ProductCode = "PROD001",
                ProductName = "Product 1",
                Stock = new ProductStockSnapshot { Erp = 50 },
                NetWeight = 10.0, // Set weight for volume calculations
                MinimalManufactureQuantity = 10,
                SalesHistory = CreateSalesHistory(2) // 2 units per day
            },
            new ProductCatalogSnapshot
            {
                ProductCode = "PROD002",
                ProductName = "Product 2",
                Stock = new ProductStockSnapshot { Erp = 25 },
                NetWeight = 5.0, // Set weight for volume calculations
                MinimalManufactureQuantity = 20,
                SalesHistory = CreateSalesHistory(1) // 1 unit per day
            }
        };
    }

    private List<ProductSalesRecordSnapshot> CreateSalesHistory(double dailyAmount)
    {
        var sales = new List<ProductSalesRecordSnapshot>();
        var startDate = DateTime.Now.AddDays(-30);

        for (int i = 0; i < 30; i++)
        {
            sales.Add(new ProductSalesRecordSnapshot
            {
                Date = startDate.AddDays(i),
                AmountB2B = dailyAmount / 2,
                AmountB2C = dailyAmount / 2
            });
        }

        return sales;
    }

    private void SetupRepositoryMocks(ProductCatalogSnapshot semiproduct, List<ManufactureTemplate> templates, List<ProductCatalogSnapshot> products)
    {
        _catalogRepositoryMock.Setup(x => x.GetByIdAsync("SEMI001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(semiproduct);

        _manufactureClientMock.Setup(x => x.FindByIngredientAsync("SEMI001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(templates);

        foreach (var product in products)
        {
            _catalogRepositoryMock.Setup(x => x.GetByIdAsync(product.ProductCode, It.IsAny<CancellationToken>()))
                .ReturnsAsync(product);
        }

        // Setup BatchDistributionCalculator to set reasonable suggested amounts
        _batchDistributionCalculatorMock.Setup(x => x.OptimizeBatch(It.IsAny<ProductBatch>(), It.IsAny<bool>()))
            .Callback<ProductBatch, bool>((batch, minimizeResidue) =>
            {
                // Distribute all available weight among variants proportionally
                var totalWeight = batch.TotalWeight;
                var totalValidVariants = batch.ValidVariants.Count;

                foreach (var variant in batch.Variants)
                {
                    if (totalValidVariants > 0 && variant.Weight > 0)
                    {
                        // Distribute weight evenly among valid variants
                        var targetWeight = totalWeight / totalValidVariants;
                        var suggestedAmount = Math.Max(1, (int)(targetWeight / variant.Weight));
                        variant.SuggestedAmount = suggestedAmount;
                    }
                    else
                    {
                        variant.SuggestedAmount = 1; // Minimum fallback
                    }
                }

                // Adjust to use all available weight if needed
                var actualUsedWeight = batch.Variants.Sum(v => v.SuggestedAmount * v.Weight);
                if (actualUsedWeight < totalWeight * 0.9) // If using less than 90% of available
                {
                    // Increase the first variant to use more weight
                    var firstVariant = batch.Variants.FirstOrDefault();
                    if (firstVariant != null && firstVariant.Weight > 0)
                    {
                        var additionalWeight = totalWeight - actualUsedWeight;
                        var additionalUnits = (int)(additionalWeight / firstVariant.Weight);
                        firstVariant.SuggestedAmount += Math.Max(0, additionalUnits);
                    }
                }
            });
    }

    private ProductCatalogSnapshot CreateSemiproductWithNetWeight(string code, double stock)
    {
        return new ProductCatalogSnapshot
        {
            ProductCode = code,
            ProductName = $"Semiproduct {code}",
            Stock = new ProductStockSnapshot { Erp = (decimal)stock },
            MinimalManufactureQuantity = 1000
        };
    }

    private List<ManufactureTemplate> CreateManufactureTemplatesWithNetWeight()
    {
        return new List<ManufactureTemplate>
        {
            new ManufactureTemplate
            {
                ProductCode = "PROD001",
                ProductName = "Product 1",
                Amount = 100.0,
                Ingredients = new List<Ingredient>
                {
                    new Ingredient { ProductCode = "SEMI001", ProductName = "Semiproduct", Amount = 50.0 } // 50g per unit
                }
            },
            new ManufactureTemplate
            {
                ProductCode = "PROD002",
                ProductName = "Product 2",
                Amount = 50.0,
                Ingredients = new List<Ingredient>
                {
                    new Ingredient { ProductCode = "SEMI001", ProductName = "Semiproduct", Amount = 25.0 } // 25g per unit
                }
            }
        };
    }

    private List<ProductCatalogSnapshot> CreateProductsWithNetWeight()
    {
        return new List<ProductCatalogSnapshot>
        {
            new ProductCatalogSnapshot
            {
                ProductCode = "PROD001",
                ProductName = "Product 1",
                Stock = new ProductStockSnapshot { Erp = 50 },
                NetWeight = 50.0, // 50g per unit
                MinimalManufactureQuantity = 10,
                SalesHistory = CreateSalesHistory(2) // 2 units per day
            },
            new ProductCatalogSnapshot
            {
                ProductCode = "PROD002",
                ProductName = "Product 2",
                Stock = new ProductStockSnapshot { Erp = 25 },
                NetWeight = 25.0, // 25g per unit  
                MinimalManufactureQuantity = 20,
                SalesHistory = CreateSalesHistory(1) // 1 unit per day
            }
        };
    }
}