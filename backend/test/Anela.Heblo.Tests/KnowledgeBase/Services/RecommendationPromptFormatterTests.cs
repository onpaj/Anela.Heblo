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
        var result = _formatter.Apply("Před {recommendations} po", "SEKCE", hasRecommendations: true);

        Assert.Equal("Před SEKCE po", result);
    }

    [Fact]
    public void Apply_PlaceholderMissing_AppendsIntroAndSection()
    {
        var result = _formatter.Apply("Prompt bez placeholderu", "SEKCE", hasRecommendations: true);

        Assert.Equal($"Prompt bez placeholderu\n\n{RecommendationPromptFormatter.RecommendationsIntro}\nSEKCE", result);
    }

    [Fact]
    public void Apply_PlaceholderMissingAndNoRecommendations_AppendsNothing()
    {
        var result = _formatter.Apply("Prompt bez placeholderu", "(žádná)", hasRecommendations: false);

        Assert.Equal("Prompt bez placeholderu", result);
    }

    [Fact]
    public void Apply_PlaceholderPresentAndNoRecommendations_RendersZadna()
    {
        var result = _formatter.Apply("Před {recommendations} po", "(žádná)", hasRecommendations: false);

        Assert.Equal("Před (žádná) po", result);
    }

    [Fact]
    public void Format_DuplicateProductNames_ListedOnce()
    {
        var products = new Dictionary<string, ProductEnrichmentEntry>
        {
            ["MAS009001"] = new() { ProductCode = "MAS009001", ProductName = "Klidné nožky" },
            ["MAS009002"] = new() { ProductCode = "MAS009002", ProductName = "Klidné nožky" },
            ["MAS009003"] = new() { ProductCode = "MAS009003", ProductName = "Jiné nožky" },
        };
        var items = new List<RecommendationKnowledge>
        {
            new() { Id = 1, ProductFamily = "MAS009", Text = "T", Keywords = ["x"] },
        };

        var result = _formatter.Format(items, products);

        Assert.StartsWith("Řada MAS009 (Klidné nožky, Jiné nožky) —", result);
    }
}
