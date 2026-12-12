using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

/// <summary>Renders customer-care recommendations into the KB answer system prompt.</summary>
public class RecommendationPromptFormatter
{
    public const string Placeholder = "{recommendations}";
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

    public string Apply(string systemPrompt, string section)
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

        return $"{systemPrompt}\n\n{section}";
    }

    private static string FormatItem(
        RecommendationKnowledge item,
        IReadOnlyDictionary<string, ProductEnrichmentEntry> products)
    {
        var names = products.Values
            .Where(p => p.ProductCode.StartsWith(item.ProductFamily, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.ProductCode, StringComparer.Ordinal)
            .Select(p => p.ProductName);

        return $"Řada {item.ProductFamily} ({string.Join(", ", names)}) — klíčová slova: {string.Join(", ", item.Keywords)}\n{item.Text}";
    }
}
