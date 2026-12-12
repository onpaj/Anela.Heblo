using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.GetRecommendationKeywords
{
    public class GetRecommendationKeywordsHandler : IRequestHandler<GetRecommendationKeywordsRequest, GetRecommendationKeywordsResponse>
    {
        private const int KeywordSuggestionLimit = 20;

        private readonly IProductRecommendationRepository _repository;
        private readonly IProblemTagVocabulary _tags;
        private readonly ILogger<GetRecommendationKeywordsHandler> _logger;

        public GetRecommendationKeywordsHandler(
            IProductRecommendationRepository repository,
            IProblemTagVocabulary tags,
            ILogger<GetRecommendationKeywordsHandler> logger)
        {
            _repository = repository;
            _tags = tags;
            _logger = logger;
        }

        public async Task<GetRecommendationKeywordsResponse> Handle(GetRecommendationKeywordsRequest request, CancellationToken cancellationToken)
        {
            var keywords = await _repository.GetDistinctKeywordsAsync(request.Search, KeywordSuggestionLimit, cancellationToken);
            var tags = await LoadMatchingTagsAsync(request.Search, cancellationToken);

            // Existing recommendation keywords keep their spelling and rank first; KB tags fill the rest.
            var merged = keywords
                .Concat(tags)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(KeywordSuggestionLimit)
                .ToList();

            return new GetRecommendationKeywordsResponse { Keywords = merged };
        }

        private async Task<IReadOnlyList<string>> LoadMatchingTagsAsync(string? search, CancellationToken ct)
        {
            try
            {
                var tags = await _tags.GetProblemTagsAsync(ct);
                return string.IsNullOrWhiteSpace(search)
                    ? tags
                    : tags.Where(t => t.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to load KB problem tags for keyword suggestions; returning recommendation keywords only");
                return [];
            }
        }
    }
}
