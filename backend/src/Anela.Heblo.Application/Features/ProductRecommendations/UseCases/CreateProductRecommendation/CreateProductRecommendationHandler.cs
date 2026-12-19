using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Domain.Features.Users;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.CreateProductRecommendation
{
    public class CreateProductRecommendationHandler : IRequestHandler<CreateProductRecommendationRequest, CreateProductRecommendationResponse>
    {
        private readonly IProductRecommendationRepository _repository;
        private readonly ProductFamilyKeyResolver _resolver;
        private readonly ICurrentUserService _currentUserService;

        public CreateProductRecommendationHandler(
            IProductRecommendationRepository repository,
            ProductFamilyKeyResolver resolver,
            ICurrentUserService currentUserService)
        {
            _repository = repository;
            _resolver = resolver;
            _currentUserService = currentUserService;
        }

        public async Task<CreateProductRecommendationResponse> Handle(CreateProductRecommendationRequest request, CancellationToken cancellationToken)
        {
            var user = _currentUserService.GetCurrentUser();
            if (!user.IsAuthenticated || string.IsNullOrEmpty(user.Id))
                return new CreateProductRecommendationResponse(ErrorCodes.ProductRecommendationUnauthorized);

            var invalid = RecommendationInputValidator.Validate(request.Text, request.Keywords);
            if (invalid != null)
                return new CreateProductRecommendationResponse(invalid.Value.Code, invalid.Value.Params);

            var resolution = await _resolver.ResolveAsync(request.ProductCode, cancellationToken);
            if (resolution.Error != null)
            {
                return new CreateProductRecommendationResponse(resolution.Error.Value,
                    new Dictionary<string, string> { { "productCode", request.ProductCode ?? string.Empty } });
            }

            var entity = ProductRecommendation.Create(
                RecommendationKeyType.ProductFamily,
                resolution.ProductKey!,
                request.Text,
                request.Keywords,
                user.Id,
                user.Name,
                DateTime.UtcNow);

            await _repository.AddAsync(entity, cancellationToken);
            await _repository.SaveChangesAsync(cancellationToken);

            return new CreateProductRecommendationResponse { Item = ProductRecommendationMapper.ToDto(entity) };
        }
    }
}
