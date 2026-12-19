using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Infrastructure;
using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Persistence.ProductRecommendations;
using Microsoft.Extensions.DependencyInjection;

namespace Anela.Heblo.Application.Features.ProductRecommendations
{
    public static class ProductRecommendationsModule
    {
        public static IServiceCollection AddProductRecommendationsModule(this IServiceCollection services)
        {
            services.AddScoped<IProductRecommendationRepository, ProductRecommendationRepository>();
            services.AddScoped<ProductFamilyKeyResolver>();
            services.AddScoped<IRecommendationKnowledgeSource, ProductRecommendationKnowledgeSource>();

            // MediatR handlers are automatically registered by MediatR scan

            return services;
        }
    }
}
