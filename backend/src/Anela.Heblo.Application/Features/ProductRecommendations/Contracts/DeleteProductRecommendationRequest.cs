using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class DeleteProductRecommendationRequest : IRequest<DeleteProductRecommendationResponse>
    {
        public int Id { get; set; }
    }

    public class DeleteProductRecommendationResponse : BaseResponse
    {
        public DeleteProductRecommendationResponse() : base() { }
        public DeleteProductRecommendationResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null) : base(errorCode, parameters) { }
    }
}
