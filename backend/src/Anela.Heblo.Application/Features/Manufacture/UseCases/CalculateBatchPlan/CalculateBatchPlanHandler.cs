using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Application.Common.TimePeriods;
using Anela.Heblo.Application.Features.Manufacture.Contracts;
using Anela.Heblo.Application.Features.Manufacture.Services;
using Anela.Heblo.Domain.Features.Manufacture;
using MediatR;

namespace Anela.Heblo.Application.Features.Manufacture.UseCases.CalculateBatchPlan;

public class CalculateBatchPlanHandler : IRequestHandler<CalculateBatchPlanRequest, CalculateBatchPlanResponse>
{
    private const int DefaultFallbackDays = 30;

    private readonly IBatchPlanningService _batchPlanningService;
    private readonly IManufactureCatalogSource _catalogSource;
    private readonly IManufactureClient _manufactureClient;
    private readonly ITimePeriodResolver _timePeriodResolver;
    private readonly TimeProvider _timeProvider;

    public CalculateBatchPlanHandler(
        IBatchPlanningService batchPlanningService,
        IManufactureCatalogSource catalogSource,
        IManufactureClient manufactureClient,
        ITimePeriodResolver timePeriodResolver,
        TimeProvider timeProvider)
    {
        _batchPlanningService = batchPlanningService;
        _catalogSource = catalogSource;
        _manufactureClient = manufactureClient;
        _timePeriodResolver = timePeriodResolver;
        _timeProvider = timeProvider;
    }

    public async Task<CalculateBatchPlanResponse> Handle(CalculateBatchPlanRequest request, CancellationToken cancellationToken)
    {
        var effectiveRequest = request;

        // Can calculate even for product
        var product = await _catalogSource.GetByIdAsync(request.ProductCode, cancellationToken);
        if (product?.Type == ProductKind.Product)
        {
            var manufactureTemplate = await _manufactureClient.GetManufactureTemplateAsync(request.ProductCode, cancellationToken);
            if (manufactureTemplate == null)
            {
                return new CalculateBatchPlanResponse(ErrorCodes.ManufactureTemplateNotFound,
                    new Dictionary<string, string> { { "ProductCode", request.ProductCode } });
            }

            var productCode = request.ProductCode;
            if (manufactureTemplate.ManufactureType == ManufactureType.MultiPhase)
            {
                // For multi-phase, transform to semiproduct code as before
                productCode = manufactureTemplate.Ingredients
                    .FirstOrDefault(w => w.ProductType == ProductType.SemiProduct)?.ProductCode ?? productCode;
            }

            effectiveRequest = CreateEffectiveRequest(request, productCode, manufactureTemplate.ManufactureType);
        }

        var salesRanges = ResolveSalesRanges(request);
        return await _batchPlanningService.CalculateBatchPlan(effectiveRequest, salesRanges, cancellationToken);
    }

    private static CalculateBatchPlanRequest CreateEffectiveRequest(
        CalculateBatchPlanRequest source,
        string productCode,
        ManufactureType? manufactureType)
    {
        return new CalculateBatchPlanRequest
        {
            ProductCode = productCode,
            FromDate = source.FromDate,
            ToDate = source.ToDate,
            TimePeriod = source.TimePeriod,
            SalesMultiplier = source.SalesMultiplier,
            NdCoverageFactor = source.NdCoverageFactor,
            ControlMode = source.ControlMode,
            MmqMultiplier = source.MmqMultiplier,
            TotalWeightToUse = source.TotalWeightToUse,
            TargetDaysCoverage = source.TargetDaysCoverage,
            ProductConstraints = source.ProductConstraints,
            DirectSemiproductAmount = source.DirectSemiproductAmount,
            ManufactureType = manufactureType
        };
    }

    private IReadOnlyList<DateRange> ResolveSalesRanges(CalculateBatchPlanRequest request)
    {
        if (request.TimePeriod.HasValue)
        {
            return _timePeriodResolver.Resolve(request.TimePeriod.Value, request.FromDate, request.ToDate);
        }

        var endDate = request.ToDate ?? _timeProvider.GetUtcNow().DateTime;
        var startDate = request.FromDate ?? endDate.AddDays(-DefaultFallbackDays);
        return new[] { new DateRange(startDate, endDate) };
    }
}
