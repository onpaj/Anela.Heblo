using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.ProductRecommendations;

namespace Anela.Heblo.Application.Features.ProductRecommendations.Services
{
    /// <summary>Maps domain validation reasons to translatable error codes.</summary>
    public static class RecommendationInputValidator
    {
        public static (ErrorCodes Code, Dictionary<string, string> Params)? Validate(string? text, IEnumerable<string>? keywords)
        {
            var textReason = ProductRecommendation.ValidateText(text);
            if (textReason != null)
                return (ErrorCodes.ProductRecommendationInvalidText, new Dictionary<string, string> { { "reason", textReason } });

            var keywordReason = ProductRecommendation.ValidateKeywords(keywords);
            if (keywordReason != null)
                return (ErrorCodes.ProductRecommendationInvalidKeywords, new Dictionary<string, string> { { "reason", keywordReason } });

            return null;
        }
    }
}
