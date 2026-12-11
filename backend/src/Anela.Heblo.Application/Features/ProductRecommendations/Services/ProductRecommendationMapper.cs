using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Domain.Features.ProductRecommendations;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Services
{
    public static class ProductRecommendationMapper
    {
        public static ProductRecommendationDto ToDto(ProductRecommendation entity) => new()
        {
            Id = entity.Id,
            ProductKey = entity.ProductKey,
            Text = entity.Text,
            Keywords = entity.Keywords.ToList(),
            CreatedAt = entity.CreatedAt,
            CreatedByUsername = entity.CreatedByUsername,
            ModifiedAt = entity.ModifiedAt,
            ModifiedByUsername = entity.ModifiedByUsername
        };
    }
}
