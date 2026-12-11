using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Domain.Features.Users;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.UseCases.DeleteProductRecommendation
{
    public class DeleteProductRecommendationHandler : IRequestHandler<DeleteProductRecommendationRequest, DeleteProductRecommendationResponse>
    {
        private readonly IProductRecommendationRepository _repository;
        private readonly ICurrentUserService _currentUserService;

        public DeleteProductRecommendationHandler(IProductRecommendationRepository repository, ICurrentUserService currentUserService)
        {
            _repository = repository;
            _currentUserService = currentUserService;
        }

        public async Task<DeleteProductRecommendationResponse> Handle(DeleteProductRecommendationRequest request, CancellationToken cancellationToken)
        {
            var user = _currentUserService.GetCurrentUser();
            if (!user.IsAuthenticated || string.IsNullOrEmpty(user.Id))
                return new DeleteProductRecommendationResponse(ErrorCodes.ProductRecommendationUnauthorized);

            var entity = await _repository.GetActiveByIdAsync(request.Id, cancellationToken);
            if (entity == null)
            {
                return new DeleteProductRecommendationResponse(ErrorCodes.ProductRecommendationNotFound,
                    new Dictionary<string, string> { { "id", request.Id.ToString() } });
            }

            entity.SoftDelete(user.Id, user.Name, DateTime.UtcNow);
            await _repository.SaveChangesAsync(cancellationToken);

            return new DeleteProductRecommendationResponse();
        }
    }
}
