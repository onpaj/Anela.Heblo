using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.GetProductRecommendations
{
    public class GetProductRecommendationsHandler : IRequestHandler<GetProductRecommendationsRequest, GetProductRecommendationsResponse>
    {
        private readonly IProductRecommendationRepository _repository;
        private readonly ProductFamilyKeyResolver _resolver;

        public GetProductRecommendationsHandler(IProductRecommendationRepository repository, ProductFamilyKeyResolver resolver)
        {
            _repository = repository;
            _resolver = resolver;
        }

        public async Task<GetProductRecommendationsResponse> Handle(GetProductRecommendationsRequest request, CancellationToken cancellationToken)
        {
            var resolution = await _resolver.ResolveAsync(request.ProductCode, cancellationToken);
            if (resolution.Error != null)
            {
                return new GetProductRecommendationsResponse(resolution.Error.Value,
                    new Dictionary<string, string> { { "productCode", request.ProductCode ?? string.Empty } });
            }

            var items = await _repository.GetActiveByKeyAsync(RecommendationKeyType.ProductFamily, resolution.ProductKey!, cancellationToken);

            return new GetProductRecommendationsResponse
            {
                ProductKey = resolution.ProductKey!,
                Items = items.Select(ProductRecommendationMapper.ToDto).ToList()
            };
        }
    }
}
