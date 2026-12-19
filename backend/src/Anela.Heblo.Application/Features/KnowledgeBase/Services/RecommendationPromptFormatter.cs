using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

/// <summary>Renders customer-care recommendations into the KB answer system prompt.</summary>
public class RecommendationPromptFormatter
{
    public const string Placeholder = "{recommendations}";

    /// <summary>Labels the recommendation entries as verified customer-care knowledge; shared by the default prompt and the fallback append.</summary>
    public const string RecommendationsIntro =
        "Ověřená doporučení zákaznické péče Anela (řady produktů a jejich\n" +
        "klíčová slova). Jsou to prověřené rady od kolegyň ze zákaznické péče –\n" +
        "pokud se k dotazu hodí, upřednostni je před obecnými informacemi\n" +
        "z kontextu a produkty z nich odkazuj stejným způsobem jako ostatní\n" +
        "(název produktu jako odkaz s jeho kódem):";

    private const string NoneText = "(žádná)";

    private static int _missingPlaceholderWarned;

    private readonly ILogger<RecommendationPromptFormatter> _logger;

    public RecommendationPromptFormatter(ILogger<RecommendationPromptFormatter> logger)
    {
        _logger = logger;
    }

    public string Format(
        IReadOnlyList<RecommendationKnowledge> items,
        IReadOnlyDictionary<string, ProductEnrichmentEntry> products)
    {
        if (items.Count == 0)
        {
            return NoneText;
        }

        return string.Join("\n\n", items.Select(item => FormatItem(item, products)));
    }

    public string Apply(string systemPrompt, string section, bool hasRecommendations)
    {
        if (systemPrompt.Contains(Placeholder))
        {
            return systemPrompt.Replace(Placeholder, section);
        }

        if (Interlocked.Exchange(ref _missingPlaceholderWarned, 1) == 0)
        {
            _logger.LogWarning(
                "KnowledgeBase AskQuestionSystemPrompt has no {Placeholder} placeholder; appending recommendations to the end of the prompt",
                Placeholder);
        }

        return hasRecommendations
            ? $"{systemPrompt}\n\n{RecommendationsIntro}\n{section}"
            : systemPrompt;
    }

    private static string FormatItem(
        RecommendationKnowledge item,
        IReadOnlyDictionary<string, ProductEnrichmentEntry> products)
    {
        var names = products.Values
            .Where(p => p.ProductCode.StartsWith(item.ProductFamily, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.ProductCode, StringComparer.Ordinal)
            .Select(p => p.ProductName)
            .Distinct();

        return $"Řada {item.ProductFamily} ({string.Join(", ", names)}) — klíčová slova: {string.Join(", ", item.Keywords)}\n{item.Text}";
    }
}
