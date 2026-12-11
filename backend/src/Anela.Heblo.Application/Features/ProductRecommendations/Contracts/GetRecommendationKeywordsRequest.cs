using Anela.Heblo.Application.Shared;
using MediatR;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts
{
    public class GetRecommendationKeywordsRequest : IRequest<GetRecommendationKeywordsResponse>
    {
        public string? Search { get; set; }
    }

    public class GetRecommendationKeywordsResponse : BaseResponse
    {
        public List<string> Keywords { get; set; } = new();

        public GetRecommendationKeywordsResponse() : base() { }
        public GetRecommendationKeywordsResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null) : base(errorCode, parameters) { }
    }
}
