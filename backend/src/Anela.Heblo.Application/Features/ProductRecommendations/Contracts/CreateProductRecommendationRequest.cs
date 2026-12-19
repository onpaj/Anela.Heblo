using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class CreateProductRecommendationRequest : IRequest<CreateProductRecommendationResponse>
    {
        public string ProductCode { get; set; } = null!;
        public string Text { get; set; } = null!;
        public List<string> Keywords { get; set; } = new();
    }

    public class CreateProductRecommendationResponse : BaseResponse
    {
        public ProductRecommendationDto Item { get; set; } = null!;

        public CreateProductRecommendationResponse() : base() { }
        public CreateProductRecommendationResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null) : base(errorCode, parameters) { }
    }
}
