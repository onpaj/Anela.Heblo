using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.GetRecommendationKeywords
{
    public class GetRecommendationKeywordsHandler : IRequestHandler<GetRecommendationKeywordsRequest, GetRecommendationKeywordsResponse>
    {
        private const int KeywordSuggestionLimit = 20;

        private readonly IProductRecommendationRepository _repository;

        public GetRecommendationKeywordsHandler(IProductRecommendationRepository repository)
        {
            _repository = repository;
        }

        public async Task<GetRecommendationKeywordsResponse> Handle(GetRecommendationKeywordsRequest request, CancellationToken cancellationToken)
        {
            var keywords = await _repository.GetDistinctKeywordsAsync(request.Search, KeywordSuggestionLimit, cancellationToken);
            return new GetRecommendationKeywordsResponse { Keywords = keywords.ToList() };
        }
    }
}
