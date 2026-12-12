namespace Anela.Heblo.Application.Features.ProductRecommendations.Contracts;

/// <summary>
/// Knowledge-base problem tags, most frequent first. Shared so recommendation keywords
/// can be suggested in the same vocabulary the KB question tagger uses.
/// </summary>
public interface IProblemTagVocabulary
{
    Task<IReadOnlyList<string>> GetProblemTagsAsync(CancellationToken ct);
}
