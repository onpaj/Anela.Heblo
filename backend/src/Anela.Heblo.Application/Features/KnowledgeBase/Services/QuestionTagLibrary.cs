using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Shared.Rag;
using Anela.Heblo.Domain.Features.Rag;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public sealed class QuestionTagLibrary : IQuestionTagLibrary, IProblemTagVocabulary
{
    public const string Placeholder = "{EXISTING_TAGS}";
    public const int MaxLibraryTagsPerKind = 200;
    public const string EmptyLibraryText = "(zatím žádné)";

    // The library is read on every KB search but changes slowly; a short TTL keeps the full-table
    // aggregation off the question latency path while new tags still show up within minutes.
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private const string CacheKey = "KnowledgeBase:QuestionTagLibrary";
    private const string VocabularyCacheKey = "KnowledgeBase:RecommendationVocabulary";

    private readonly IRagInteractionLogRepository _repository;
    private readonly IRecommendationKnowledgeSource _recommendations;
    private readonly IMemoryCache _cache;
    private readonly ILogger<QuestionTagLibrary> _logger;

    public QuestionTagLibrary(IRagInteractionLogRepository repository, IRecommendationKnowledgeSource recommendations, IMemoryCache cache, ILogger<QuestionTagLibrary> logger)
    {
        _repository = repository;
        _recommendations = recommendations;
        _cache = cache;
        _logger = logger;
    }

    public async Task<RagQueryExpansionConfig> BuildExpansionConfigAsync(RagQueryExpansionConfig baseConfig, CancellationToken ct)
    {
        if (!baseConfig.Prompt.Contains(Placeholder, StringComparison.Ordinal))
            return baseConfig;

        var counts = await LoadCountsAsync(ct);
        var keywords = await LoadVocabularyAsync(ct);
        var library = $"Problémy: {FormatProblems(counts, keywords)}\nProdukty: {Format(counts, RagTagKind.Product)}";

        return baseConfig with { Prompt = baseConfig.Prompt.Replace(Placeholder, library, StringComparison.Ordinal) };
    }

    public async Task<IReadOnlyList<string>> GetProblemTagsAsync(CancellationToken ct)
    {
        var counts = await LoadCountsAsync(ct);
        return OrderedTags(counts, RagTagKind.Problem).ToList();
    }

    private async Task<IReadOnlyList<string>> LoadVocabularyAsync(CancellationToken ct)
    {
        if (_cache.TryGetValue(VocabularyCacheKey, out IReadOnlyList<string>? cached) && cached is not null)
            return cached;

        try
        {
            var keywords = await _recommendations.GetVocabularyAsync(ct);
            return _cache.Set(VocabularyCacheKey, keywords, CacheDuration);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Tagging still works with KB tags alone — recommendation keywords are only a vocabulary boost.
            _logger.LogError(ex, "Failed to load recommendation vocabulary; continuing with KB tags only");
            return [];
        }
    }

    private async Task<IReadOnlyList<RagTagCount>> LoadCountsAsync(CancellationToken ct)
    {
        if (_cache.TryGetValue(CacheKey, out IReadOnlyList<RagTagCount>? cached) && cached is not null)
            return cached;

        try
        {
            var counts = await _repository.GetTagCountsAsync(RagFeature.KnowledgeBase, from: null, toExclusive: null, ct);
            return _cache.Set(CacheKey, counts, CacheDuration);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Tagging still works without the library — the model just gets no reuse guidance this time.
            _logger.LogError(ex, "Failed to load KB question tag library; continuing with an empty library");
            return [];
        }
    }

    private static IEnumerable<string> OrderedTags(IReadOnlyList<RagTagCount> counts, RagTagKind kind) =>
        counts
            .Where(c => c.Kind == kind)
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Tag, StringComparer.Ordinal)
            .Select(c => c.Tag);

    // Recommendation keywords go first and are not subject to the per-kind cap, so a curated
    // keyword is never crowded out by frequent KB tags; a tag spelled like a keyword is listed once.
    private static string FormatProblems(IReadOnlyList<RagTagCount> counts, IReadOnlyList<string> keywords)
    {
        var keywordSet = new HashSet<string>(keywords, StringComparer.OrdinalIgnoreCase);
        var tags = OrderedTags(counts, RagTagKind.Problem)
            .Where(t => !keywordSet.Contains(t))
            .Take(MaxLibraryTagsPerKind);

        return Join(keywords.Concat(tags));
    }

    private static string Format(IReadOnlyList<RagTagCount> counts, RagTagKind kind) =>
        Join(OrderedTags(counts, kind).Take(MaxLibraryTagsPerKind));

    private static string Join(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count == 0 ? EmptyLibraryText : string.Join(", ", list);
    }
}
