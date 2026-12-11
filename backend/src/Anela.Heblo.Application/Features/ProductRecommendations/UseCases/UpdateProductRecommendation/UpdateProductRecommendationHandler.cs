using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Domain.Features.Users;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.UpdateProductRecommendation
{
    public class UpdateProductRecommendationHandler : IRequestHandler<UpdateProductRecommendationRequest, UpdateProductRecommendationResponse>
    {
        private readonly IProductRecommendationRepository _repository;
        private readonly ICurrentUserService _currentUserService;

        public UpdateProductRecommendationHandler(IProductRecommendationRepository repository, ICurrentUserService currentUserService)
        {
            _repository = repository;
            _currentUserService = currentUserService;
        }

        public async Task<UpdateProductRecommendationResponse> Handle(UpdateProductRecommendationRequest request, CancellationToken cancellationToken)
        {
            var user = _currentUserService.GetCurrentUser();
            if (!user.IsAuthenticated || string.IsNullOrEmpty(user.Id))
                return new UpdateProductRecommendationResponse(ErrorCodes.ProductRecommendationUnauthorized);

            var invalid = RecommendationInputValidator.Validate(request.Text, request.Keywords);
            if (invalid != null)
                return new UpdateProductRecommendationResponse(invalid.Value.Code, invalid.Value.Params);

            var entity = await _repository.GetActiveByIdAsync(request.Id, cancellationToken);
            if (entity == null)
            {
                return new UpdateProductRecommendationResponse(ErrorCodes.ProductRecommendationNotFound,
                    new Dictionary<string, string> { { "id", request.Id.ToString() } });
            }

            entity.Update(request.Text, request.Keywords, user.Id, user.Name, DateTime.UtcNow);
            await _repository.SaveChangesAsync(cancellationToken);

            return new UpdateProductRecommendationResponse { Item = ProductRecommendationMapper.ToDto(entity) };
        }
    }
}
