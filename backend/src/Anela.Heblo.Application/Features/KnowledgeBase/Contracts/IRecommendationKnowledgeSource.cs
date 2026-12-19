namespace Anela.Heblo.Application.Features.KnowledgeBase.Contracts;

/// <summary>
/// KnowledgeBase-owned read-only abstraction over customer-care product recommendations.
/// Implemented by the ProductRecommendations module.
/// </summary>
public interface IRecommendationKnowledgeSource
{
    Task<IReadOnlyList<RecommendationKnowledge>> FindAsync(
        IReadOnlyCollection<string> problemTags, IReadOnlyCollection<string> productFamilies,
        int limit, CancellationToken ct);

    /// <summary>Lowercased, distinct recommendation keywords.</summary>
    Task<IReadOnlyList<string>> GetVocabularyAsync(CancellationToken ct);
}

public enum RecommendationMatchKind
{
    Product = 1,
    Tag = 2,
}

public class RecommendationKnowledge
{
    public int Id { get; set; }
    public string ProductFamily { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public List<string> Keywords { get; set; } = [];
    public RecommendationMatchKind MatchedOn { get; set; }

    /// <summary>The matching tag, or the family code for product matches.</summary>
    public string MatchedValue { get; set; } = string.Empty;
}
