using Anela.Heblo.Application.Common.TimePeriods;
using Anela.Heblo.Application.Features.Manufacture.Contracts;
using Anela.Heblo.Application.Features.Manufacture.Services;
using Anela.Heblo.Application.Features.Manufacture.UseCases.CalculateBatchPlan;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.Manufacture;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.Manufacture;

public class CalculateBatchPlanHandlerTests
{
    private static readonly DateTimeOffset FixedClock =
        new DateTimeOffset(2026, 03, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IBatchPlanningService> _batchPlanningServiceMock;
    private readonly Mock<IManufactureClient> _manufactureClientMock;
    private readonly Mock<IManufactureCatalogSource> _catalogRepositoryMock;
    private readonly Mock<ITimePeriodResolver> _timePeriodResolverMock;
    private readonly Mock<TimeProvider> _timeProviderMock;
    private readonly CalculateBatchPlanHandler _handler;

    public CalculateBatchPlanHandlerTests()
    {
        _batchPlanningServiceMock = new Mock<IBatchPlanningService>();
        _catalogRepositoryMock = new Mock<IManufactureCatalogSource>();
        _manufactureClientMock = new Mock<IManufactureClient>();
        _timePeriodResolverMock = new Mock<ITimePeriodResolver>();
        _timeProviderMock = new Mock<TimeProvider>();
        _timeProviderMock.Setup(tp => tp.GetUtcNow()).Returns(FixedClock);

        // Set up default behavior for catalog repository to avoid null reference exceptions
        _catalogRepositoryMock
            .Setup(x => x.GetByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductCatalogSnapshot?)null);

        _handler = new CalculateBatchPlanHandler(
            _batchPlanningServiceMock.Object,
            _catalogRepositoryMock.Object,
            _manufactureClientMock.Object,
            _timePeriodResolverMock.Object,
            _timeProviderMock.Object);
    }

    [Fact]
    public async Task Handle_ValidRequest_CallsBatchPlanningService()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        var expectedResponse = new CalculateBatchPlanResponse
        {
            Success = true,
            Semiproduct = new SemiproductInfoDto
            {
                ProductCode = "SEMI001",
                ProductName = "Test Semiproduct",
                AvailableStock = 1000
            },
            ProductSizes = new List<BatchPlanItemDto>(),
            Summary = new BatchPlanSummaryDto
            {
                UsedControlMode = BatchPlanControlMode.MmqMultiplier,
                TotalProductSizes = 0,
                TotalVolumeUsed = 0,
                TotalVolumeAvailable = 1000,
                VolumeUtilizationPercentage = 0
            }
        };

        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(request, It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedResponse);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("SEMI001", result.Semiproduct.ProductCode);

        _batchPlanningServiceMock.Verify(
            x => x.CalculateBatchPlan(request, It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ServiceThrowsException_PropagatesException()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "INVALID",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0
        };

        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(It.IsAny<CalculateBatchPlanRequest>(), It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Semiproduct not found"));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            _handler.Handle(request, CancellationToken.None));
        Assert.Contains("Semiproduct not found", exception.Message);
    }

    [Fact]
    public async Task Handle_TimePeriodSet_ResolvesViaTimePeriodResolver()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            TimePeriod = TimePeriod.Q9M
        };

        var resolvedRanges = new[]
        {
            new DateRange(DateTime.Now.AddMonths(-6), DateTime.Now),
            new DateRange(DateTime.Now.AddYears(-1), DateTime.Now.AddYears(-1).AddMonths(3))
        };

        _timePeriodResolverMock
            .Setup(x => x.Resolve(TimePeriod.Q9M, It.IsAny<DateTime?>(), It.IsAny<DateTime?>()))
            .Returns(resolvedRanges);

        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(request, It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CalculateBatchPlanResponse { Success = true });

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _timePeriodResolverMock.Verify(
            x => x.Resolve(TimePeriod.Q9M, It.IsAny<DateTime?>(), It.IsAny<DateTime?>()),
            Times.Once);
        _batchPlanningServiceMock.Verify(
            x => x.CalculateBatchPlan(request, resolvedRanges, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_TimePeriodNull_UsesSingleRangeFromFromDateToDate()
    {
        // Arrange
        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2026, 3, 31);
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            FromDate = from,
            ToDate = to,
            TimePeriod = null
        };

        IReadOnlyList<DateRange>? capturedRanges = null;
        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(request, It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .Callback<CalculateBatchPlanRequest, IReadOnlyList<DateRange>, CancellationToken>((_, ranges, _) => capturedRanges = ranges)
            .ReturnsAsync(new CalculateBatchPlanResponse { Success = true });

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(capturedRanges);
        Assert.Single(capturedRanges!);
        Assert.Equal(from, capturedRanges![0].From);
        Assert.Equal(to, capturedRanges[0].To);
        _timePeriodResolverMock.Verify(
            x => x.Resolve(It.IsAny<TimePeriod>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_TimePeriodNullAndToDateNull_UsesInjectedClockAsEndDate()
    {
        // Arrange
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "SEMI001",
            ControlMode = BatchPlanControlMode.MmqMultiplier,
            MmqMultiplier = 1.0,
            FromDate = null,
            ToDate = null,
            TimePeriod = null
        };

        IReadOnlyList<DateRange>? capturedRanges = null;
        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(request, It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .Callback<CalculateBatchPlanRequest, IReadOnlyList<DateRange>, CancellationToken>((_, ranges, _) => capturedRanges = ranges)
            .ReturnsAsync(new CalculateBatchPlanResponse { Success = true });

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        Assert.NotNull(capturedRanges);
        Assert.Single(capturedRanges!);
        Assert.Equal(FixedClock.DateTime, capturedRanges![0].To);
        Assert.Equal(FixedClock.DateTime.AddDays(-30), capturedRanges[0].From);
        _timePeriodResolverMock.Verify(
            x => x.Resolve(It.IsAny<TimePeriod>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>()),
            Times.Never);
    }

    private void SetupProductTemplate(ManufactureType type, params Ingredient[] ingredients)
    {
        _catalogRepositoryMock
            .Setup(x => x.GetByIdAsync("PROD001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductCatalogSnapshot { ProductCode = "PROD001", Type = ProductKind.Product });

        _manufactureClientMock
            .Setup(x => x.GetManufactureTemplateAsync("PROD001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ManufactureTemplate
            {
                ProductCode = "PROD001",
                ManufactureType = type,
                Ingredients = ingredients.ToList()
            });
    }

    private async Task<CalculateBatchPlanRequest> HandleAndCaptureForwardedRequest(CalculateBatchPlanRequest request)
    {
        CalculateBatchPlanRequest? forwarded = null;
        _batchPlanningServiceMock
            .Setup(x => x.CalculateBatchPlan(It.IsAny<CalculateBatchPlanRequest>(), It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()))
            .Callback<CalculateBatchPlanRequest, IReadOnlyList<DateRange>, CancellationToken>((r, _, _) => forwarded = r)
            .ReturnsAsync(new CalculateBatchPlanResponse { Success = true });

        await _handler.Handle(request, CancellationToken.None);

        Assert.NotNull(forwarded);
        return forwarded!;
    }

    private static CalculateBatchPlanRequest NewProductRequest() => new()
    {
        ProductCode = "PROD001",
        ControlMode = BatchPlanControlMode.MmqMultiplier,
        MmqMultiplier = 1.0
    };

    [Fact]
    public async Task Handle_ProductWithoutManufactureTemplate_ReturnsManufactureTemplateNotFoundError()
    {
        _catalogRepositoryMock
            .Setup(x => x.GetByIdAsync("PROD001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductCatalogSnapshot { ProductCode = "PROD001", Type = ProductKind.Product });
        _manufactureClientMock
            .Setup(x => x.GetManufactureTemplateAsync("PROD001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((ManufactureTemplate?)null);

        var result = await _handler.Handle(NewProductRequest(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.ManufactureTemplateNotFound, result.ErrorCode);
        Assert.Equal("PROD001", result.Params!["ProductCode"]);
        _batchPlanningServiceMock.Verify(
            x => x.CalculateBatchPlan(It.IsAny<CalculateBatchPlanRequest>(), It.IsAny<IReadOnlyList<DateRange>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ProductMultiPhase_DoesNotMutateRequestAndForwardsSemiproductCode()
    {
        SetupProductTemplate(
            ManufactureType.MultiPhase,
            new Ingredient { ProductCode = "SEMI001", ProductType = ProductType.SemiProduct });
        var request = NewProductRequest();

        var forwarded = await HandleAndCaptureForwardedRequest(request);

        Assert.Equal("PROD001", request.ProductCode);
        Assert.Null(request.ManufactureType);
        Assert.NotSame(request, forwarded);
        Assert.Equal("SEMI001", forwarded.ProductCode);
        Assert.Equal(ManufactureType.MultiPhase, forwarded.ManufactureType);
    }

    [Fact]
    public async Task Handle_ProductSinglePhase_KeepsProductCodeAndDoesNotMutateRequest()
    {
        SetupProductTemplate(
            ManufactureType.SinglePhase,
            new Ingredient { ProductCode = "SEMI001", ProductType = ProductType.SemiProduct });
        var request = NewProductRequest();

        var forwarded = await HandleAndCaptureForwardedRequest(request);

        Assert.Null(request.ManufactureType);
        Assert.Equal("PROD001", request.ProductCode);
        Assert.Equal("PROD001", forwarded.ProductCode);
        Assert.Equal(ManufactureType.SinglePhase, forwarded.ManufactureType);
    }

    [Fact]
    public async Task Handle_ProductMultiPhaseWithoutSemiproductIngredient_ForwardsOriginalProductCode()
    {
        SetupProductTemplate(
            ManufactureType.MultiPhase,
            new Ingredient { ProductCode = "MAT001", ProductType = ProductType.Material });
        var request = NewProductRequest();

        var forwarded = await HandleAndCaptureForwardedRequest(request);

        Assert.Equal("PROD001", request.ProductCode);
        Assert.Equal("PROD001", forwarded.ProductCode);
        Assert.Equal(ManufactureType.MultiPhase, forwarded.ManufactureType);
    }

    [Fact]
    public async Task Handle_ProductRequest_ForwardedRequestCopiesAllOtherProperties()
    {
        SetupProductTemplate(
            ManufactureType.MultiPhase,
            new Ingredient { ProductCode = "SEMI001", ProductType = ProductType.SemiProduct });
        var request = new CalculateBatchPlanRequest
        {
            ProductCode = "PROD001",
            FromDate = new DateTime(2026, 1, 1),
            ToDate = new DateTime(2026, 2, 1),
            TimePeriod = TimePeriod.Q9M,
            SalesMultiplier = 1.7,
            ControlMode = BatchPlanControlMode.TotalWeight,
            MmqMultiplier = 2.5,
            TotalWeightToUse = 1234.5,
            TargetDaysCoverage = 42,
            ProductConstraints = new List<ProductSizeConstraint>
            {
                new() { ProductCode = "PROD001-A", IsFixed = true, FixedQuantity = 3 }
            },
            DirectSemiproductAmount = 99.9,
            ManufactureType = null
        };
        _timePeriodResolverMock
            .Setup(x => x.Resolve(It.IsAny<TimePeriod>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>()))
            .Returns(new[] { new DateRange(new DateTime(2026, 1, 1), new DateTime(2026, 2, 1)) });

        var forwarded = await HandleAndCaptureForwardedRequest(request);

        var excluded = new[] { nameof(CalculateBatchPlanRequest.ProductCode), nameof(CalculateBatchPlanRequest.ManufactureType) };
        var properties = typeof(CalculateBatchPlanRequest)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && !excluded.Contains(p.Name))
            .ToList();

        Assert.NotEmpty(properties);
        foreach (var property in properties)
        {
            Assert.True(
                Equals(property.GetValue(request), property.GetValue(forwarded)),
                $"Property {property.Name} was not copied to the forwarded request.");
            Assert.NotNull(property.GetValue(request));
        }
    }
}
