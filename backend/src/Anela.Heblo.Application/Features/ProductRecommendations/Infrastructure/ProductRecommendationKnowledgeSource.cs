using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Domain.Features.ProductRecommendations;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Infrastructure;

public class ProductRecommendationKnowledgeSource : IRecommendationKnowledgeSource
{
    private const int VocabularyLimit = 1000;

    private readonly IProductRecommendationRepository _repository;

    public ProductRecommendationKnowledgeSource(IProductRecommendationRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<RecommendationKnowledge>> FindAsync(
        IReadOnlyCollection<string> problemTags, IReadOnlyCollection<string> productFamilies,
        int limit, CancellationToken ct)
    {
        var results = new List<RecommendationKnowledge>();
        var seenIds = new HashSet<int>();

        if (productFamilies.Count > 0)
        {
            var byProduct = await _repository.GetActiveByProductKeysAsync(
                RecommendationKeyType.ProductFamily, productFamilies, ct);
            foreach (var row in byProduct)
            {
                if (seenIds.Add(row.Id))
                    results.Add(ToKnowledge(row, RecommendationMatchKind.Product, row.ProductKey));
            }
        }

        if (problemTags.Count > 0)
        {
            var byTag = await _repository.GetActiveByKeywordsAsync(problemTags, ct);
            foreach (var row in byTag)
            {
                if (!seenIds.Add(row.Id))
                    continue;
                var tag = problemTags.FirstOrDefault(t =>
                    row.Keywords.Any(k => string.Equals(k, t, StringComparison.OrdinalIgnoreCase)))
                    ?? row.Keywords.FirstOrDefault()
                    ?? string.Empty;
                results.Add(ToKnowledge(row, RecommendationMatchKind.Tag, tag));
            }
        }

        return results.Take(limit).ToList();
    }

    public async Task<IReadOnlyList<string>> GetVocabularyAsync(CancellationToken ct)
    {
        var keywords = await _repository.GetDistinctKeywordsAsync(null, VocabularyLimit, ct);
        return keywords
            .Select(k => k.ToLowerInvariant())
            .Distinct()
            .ToList();
    }

    private static RecommendationKnowledge ToKnowledge(
        ProductRecommendation row, RecommendationMatchKind kind, string matchedValue) => new()
        {
            Id = row.Id,
            ProductFamily = row.ProductKey,
            Text = row.Text,
            Keywords = [.. row.Keywords],
            MatchedOn = kind,
            MatchedValue = matchedValue,
        };
}
