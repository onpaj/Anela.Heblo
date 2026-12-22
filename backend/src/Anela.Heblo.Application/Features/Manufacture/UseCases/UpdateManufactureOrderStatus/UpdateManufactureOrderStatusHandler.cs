using Anela.Heblo.Application.Features.Manufacture.Contracts;
using Anela.Heblo.Application.Features.Manufacture.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Manufacture;
using Anela.Heblo.Domain.Features.Users;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.Manufacture.UseCases.UpdateManufactureOrderStatus;

public class UpdateManufactureOrderStatusHandler : IRequestHandler<UpdateManufactureOrderStatusRequest, UpdateManufactureOrderStatusResponse>
{
    private readonly IManufactureOrderRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UpdateManufactureOrderStatusHandler> _logger;
    private readonly ICurrentUserService _currentUserService;
    private readonly IManufactureInventoryWriteDownService _inventoryWriteDownService;
    private readonly IManufactureConditionsCaptureService _conditionsCaptureService;
    private readonly IManufactureCatalogSource _catalogSource;

    public UpdateManufactureOrderStatusHandler(
        IManufactureOrderRepository repository,
        TimeProvider timeProvider,
        ILogger<UpdateManufactureOrderStatusHandler> logger,
        ICurrentUserService currentUserService,
        IManufactureInventoryWriteDownService inventoryWriteDownService,
        IManufactureConditionsCaptureService conditionsCaptureService,
        IManufactureCatalogSource catalogSource)
    {
        _repository = repository;
        _timeProvider = timeProvider;
        _logger = logger;
        _currentUserService = currentUserService;
        _inventoryWriteDownService = inventoryWriteDownService;
        _conditionsCaptureService = conditionsCaptureService;
        _catalogSource = catalogSource;
    }

    public async Task<UpdateManufactureOrderStatusResponse> Handle(UpdateManufactureOrderStatusRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var order = await _repository.GetOrderByIdAsync(request.Id, cancellationToken);

            if (order == null)
            {
                return new UpdateManufactureOrderStatusResponse(Application.Shared.ErrorCodes.ResourceNotFound,
                    new Dictionary<string, string> { { "id", request.Id.ToString() } });
            }

            var oldState = order.State;

            // Validate state transition (basic validation - can be extended)
            if (!order.CanTransitionTo(request.NewState))
            {
                return new UpdateManufactureOrderStatusResponse(Application.Shared.ErrorCodes.InvalidOperation,
                    new Dictionary<string, string>
                    {
                        { "oldState", oldState.ToString() },
                        { "newState", request.NewState.ToString() }
                    });
            }

            var currentUserName = _currentUserService.GetCurrentUser().GetDisplayName();

            // Update state
            order.ChangeState(request.NewState, _timeProvider.GetUtcNow().DateTime, currentUserName);

            if (request.ManualActionRequired.HasValue)
                order.ManualActionRequired = request.ManualActionRequired.Value;
            if (request.WeightWithinTolerance.HasValue)
                order.WeightWithinTolerance = request.WeightWithinTolerance.Value;

            if (request.WeightDifference.HasValue)
                order.WeightDifference = request.WeightDifference.Value;

            order.ApplyErpDocuments(
                stampedAtUtc: _timeProvider.GetUtcNow().DateTime,
                erpOrderNumberSemiproduct: request.SemiProductOrderCode,
                erpOrderNumberProduct: request.ProductOrderCode,
                docMaterialIssueForSemiProduct: request.FlexiDocMaterialIssueForSemiProduct,
                docSemiProductReceipt: request.FlexiDocSemiProductReceipt,
                docSemiProductIssueForProduct: request.FlexiDocSemiProductIssueForProduct,
                docMaterialIssueForProduct: request.FlexiDocMaterialIssueForProduct,
                docProductReceipt: request.FlexiDocProductReceipt);

            if (request.Note != null)
            {
                order.Notes.Add(new ManufactureOrderNote()
                {
                    Text = request.Note,
                    CreatedAt = order.StateChangedAt,
                    CreatedByUser = order.StateChangedByUser
                });
            }

            if (request.NewState is ManufactureOrderState.SemiProductManufactured or ManufactureOrderState.Completed
                && order.ConditionsReadings.All(r => r.Stage != request.NewState))
            {
                var reading = await _conditionsCaptureService.CaptureAsync(order, request.NewState, cancellationToken);
                order.ConditionsReadings.Add(reading);
            }

            if (request.NewState == ManufactureOrderState.Completed)
            {
                await _inventoryWriteDownService.WriteDownAsync(order, currentUserName, cancellationToken);
            }

            await _repository.UpdateOrderAsync(order, cancellationToken);

            // The state change moves the product in or out of the planned totals the catalog
            // caches, so refresh them instead of waiting for the scheduled background refresh.
            await _catalogSource.RefreshPlannedDataSafelyAsync(_logger, order.Id, cancellationToken);

            return new UpdateManufactureOrderStatusResponse
            {
                OldState = oldState.ToString(),
                NewState = request.NewState.ToString(),
                StateChangedAt = order.StateChangedAt,
                StateChangedByUser = order.StateChangedByUser
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating manufacture order status for order {OrderId}", request.Id);
            return new UpdateManufactureOrderStatusResponse(ErrorCodes.InternalServerError);
        }
    }
}
