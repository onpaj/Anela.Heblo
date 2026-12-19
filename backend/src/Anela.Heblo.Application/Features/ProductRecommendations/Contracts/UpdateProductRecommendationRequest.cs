using System.Text.Json.Serialization;
using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class UpdateProductRecommendationRequest : IRequest<UpdateProductRecommendationResponse>
    {
        /// <summary>Set by the controller from the route.</summary>
        [JsonIgnore]
        public int Id { get; set; }

        public string Text { get; set; } = null!;
        public List<string> Keywords { get; set; } = new();
    }

    public class UpdateProductRecommendationResponse : BaseResponse
    {
        public ProductRecommendationDto Item { get; set; } = null!;

        public UpdateProductRecommendationResponse() : base() { }
        public UpdateProductRecommendationResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null) : base(errorCode, parameters) { }
    }
}
