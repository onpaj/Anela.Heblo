using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class GetProductRecommendationsRequest : IRequest<GetProductRecommendationsResponse>
    {
        public string ProductCode { get; set; } = null!;
    }

    public class GetProductRecommendationsResponse : BaseResponse
    {
        public string ProductKey { get; set; } = string.Empty;
        public List<ProductRecommendationDto> Items { get; set; } = new();

        public GetProductRecommendationsResponse() : base() { }
        public GetProductRecommendationsResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null) : base(errorCode, parameters) { }
    }
}
