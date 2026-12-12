using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Anela.Heblo.Xcc;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public class ProductFamilyMatcher
{
    public const int MaxFamiliesPerTag = 5;
    public const int FamilyKeyLength = 6;

    private readonly IProductEnrichmentCache _cache;

    public ProductFamilyMatcher(IProductEnrichmentCache cache)
    {
        _cache = cache;
    }

    private const int MinTagLength = 3;

    public async Task<IReadOnlyList<string>> MatchFamiliesAsync(
        IReadOnlyCollection<string> productTags, CancellationToken ct)
    {
        var tags = productTags
            .Select(t => t.NormalizeForSearch().Trim())
            .Where(t => t.Length >= MinTagLength)
            .Distinct()
            .ToList();
        if (tags.Count == 0)
        {
            return Array.Empty<string>();
        }

        var lookup = await _cache.GetProductLookupAsync(ct);
        var products = lookup.Values
            .Where(p => p.ProductCode.Length >= FamilyKeyLength)
            .Select(p => (Family: p.ProductCode[..FamilyKeyLength].ToUpperInvariant(),
                          Name: p.ProductName.NormalizeForSearch()))
            .ToList();

        var families = new List<string>();
        foreach (var tag in tags)
        {
            var matched = products
                .Where(p => p.Name.Contains(tag) || (p.Name.Length > 0 && tag.Contains(p.Name)))
                .Select(p => p.Family)
                .Distinct()
                .ToList();
            if (matched.Count == 0 || matched.Count > MaxFamiliesPerTag)
            {
                continue;
            }

            families.AddRange(matched);
        }

        return families.Distinct().ToList();
    }
}
