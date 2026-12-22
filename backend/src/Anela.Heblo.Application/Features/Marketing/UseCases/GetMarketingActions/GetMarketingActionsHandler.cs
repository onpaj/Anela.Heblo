using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anela.Heblo.Application.Features.Marketing.Contracts;
using Anela.Heblo.Domain.Features.Marketing;
using MediatR;

namespace Anela.Heblo.Application.Features.Marketing.UseCases.GetMarketingActions
{
    public class GetMarketingActionsHandler : IRequestHandler<GetMarketingActionsRequest, GetMarketingActionsResponse>
    {
        private readonly IMarketingActionRepository _repository;

        public GetMarketingActionsHandler(IMarketingActionRepository repository)
        {
            _repository = repository;
        }

        public async Task<GetMarketingActionsResponse> Handle(
            GetMarketingActionsRequest request,
            CancellationToken cancellationToken)
        {
            var result = await _repository.GetPagedAsync(
                page: request.PageNumber,
                pageSize: request.PageSize,
                searchTerm: request.SearchTerm,
                actionType: request.ActionType,
                startDateFrom: request.StartDateFrom,
                startDateTo: request.StartDateTo,
                endDateFrom: request.EndDateFrom,
                endDateTo: request.EndDateTo,
                productCodePrefix: request.ProductCodePrefix,
                includeDeleted: request.IncludeDeleted,
                cancellationToken: cancellationToken);

            return new GetMarketingActionsResponse
            {
                Actions = result.Items.Select(MarketingActionDto.FromEntity).ToList(),
                TotalCount = result.TotalCount,
                PageNumber = result.PageNumber,
                PageSize = result.PageSize,
                TotalPages = (int)Math.Ceiling((double)result.TotalCount / result.PageSize),
                HasNextPage = result.PageNumber * result.PageSize < result.TotalCount,
                HasPreviousPage = result.PageNumber > 1,
            };
        }
    }
}
