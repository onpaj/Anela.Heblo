using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase.Services;

public class RecommendationPromptFormatterTests
{
    private static readonly IReadOnlyDictionary<string, ProductEnrichmentEntry> Products =
        new Dictionary<string, ProductEnrichmentEntry>
        {
            ["MAS009001"] = new() { ProductCode = "MAS009001", ProductName = "Klidné nožky 50 ml" },
            ["MAS009002"] = new() { ProductCode = "MAS009002", ProductName = "Klidné nožky 100 ml" },
            ["KRM002001"] = new() { ProductCode = "KRM002001", ProductName = "Hydratační krém" },
        };

    private readonly RecommendationPromptFormatter _formatter = new(NullLogger<RecommendationPromptFormatter>.Instance);

    [Fact]
    public void Format_RendersFamilyProductNamesKeywordsAndText()
    {
        var items = new List<RecommendationKnowledge>
        {
            new() { Id = 1, ProductFamily = "MAS009", Text = "Doporučte masáž.", Keywords = ["atopie", "suchá kůže"] },
        };

        var result = _formatter.Format(items, Products);

        Assert.Equal(
            "Řada MAS009 (Klidné nožky 50 ml, Klidné nožky 100 ml) — klíčová slova: atopie, suchá kůže\nDoporučte masáž.",
            result);
    }

    [Fact]
    public void Format_MultipleItems_SeparatedByBlankLine()
    {
        var items = new List<RecommendationKnowledge>
        {
            new() { Id = 1, ProductFamily = "MAS009", Text = "A", Keywords = ["x"] },
            new() { Id = 2, ProductFamily = "KRM002", Text = "B", Keywords = ["y"] },
        };

        var result = _formatter.Format(items, Products);

        Assert.Contains("A\n\nŘada KRM002 (Hydratační krém)", result);
    }

    [Fact]
    public void Format_Empty_ReturnsZadna()
    {
        Assert.Equal("(žádná)", _formatter.Format([], Products));
    }

    [Fact]
    public void Apply_ReplacesPlaceholder()
    {
        var result = _formatter.Apply("Před {recommendations} po", "SEKCE");

        Assert.Equal("Před SEKCE po", result);
    }

    [Fact]
    public void Apply_AppendsWhenPlaceholderMissing()
    {
        var result = _formatter.Apply("Prompt bez placeholderu", "SEKCE");

        Assert.Equal("Prompt bez placeholderu\n\nSEKCE", result);
    }
}
