using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Anela.Heblo.Domain.Features.ProductRecommendations
{
    public interface IProductRecommendationRepository
    {
        /// <summary>Active (not deleted) recommendations for a key, newest CreatedAt first.</summary>
        Task<IReadOnlyList<ProductRecommendation>> GetActiveByKeyAsync(
            RecommendationKeyType keyType, string productKey, CancellationToken ct);

        /// <summary>Tracked entity; null when missing or deleted.</summary>
        Task<ProductRecommendation?> GetActiveByIdAsync(int id, CancellationToken ct);

        Task<IReadOnlyList<string>> GetDistinctKeywordsAsync(string? search, int limit, CancellationToken ct);

        Task AddAsync(ProductRecommendation entity, CancellationToken ct);

        Task SaveChangesAsync(CancellationToken ct);
    }
}
