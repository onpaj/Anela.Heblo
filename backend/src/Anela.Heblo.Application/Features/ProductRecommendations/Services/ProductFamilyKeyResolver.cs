using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Services
{
    public class KeyResolution
    {
        public string? ProductKey { get; init; }
        public ErrorCodes? Error { get; init; }
    }

    /// <summary>Maps a product code to its family key, accepting only Product and Goods.</summary>
    public class ProductFamilyKeyResolver
    {
        private readonly ICatalogRepository _catalogRepository;

        public ProductFamilyKeyResolver(ICatalogRepository catalogRepository)
        {
            _catalogRepository = catalogRepository;
        }

        public async Task<KeyResolution> ResolveAsync(string productCode, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(productCode))
                return new KeyResolution { Error = ErrorCodes.ProductRecommendationProductNotFound };

            var product = await _catalogRepository.GetByIdAsync(productCode.Trim(), ct);
            if (product == null)
                return new KeyResolution { Error = ErrorCodes.ProductRecommendationProductNotFound };

            if (product.Type != ProductType.Product && product.Type != ProductType.Goods)
                return new KeyResolution { Error = ErrorCodes.ProductRecommendationProductTypeNotSupported };

            var family = product.ProductFamily;
            if (string.IsNullOrWhiteSpace(family))
                return new KeyResolution { Error = ErrorCodes.ProductRecommendationProductNotFound };

            return new KeyResolution { ProductKey = family.Trim().ToUpperInvariant() };
        }
    }
}
