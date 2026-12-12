using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase.Services;

public class ProductFamilyMatcherTests
{
    private static (ProductFamilyMatcher Matcher, Mock<IProductEnrichmentCache> Cache) Create(
        params (string Code, string Name)[] products)
    {
        var lookup = products.ToDictionary(
            p => p.Code,
            p => new ProductEnrichmentEntry { ProductCode = p.Code, ProductName = p.Name });
        var cache = new Mock<IProductEnrichmentCache>();
        cache.Setup(c => c.GetProductLookupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(lookup);
        return (new ProductFamilyMatcher(cache.Object), cache);
    }

    [Fact]
    public async Task MatchesNameIgnoringCaseAndDiacritics()
    {
        var (matcher, _) = Create(("MAS009", "Klidné nožky 50 ml"));

        var result = await matcher.MatchFamiliesAsync(new[] { "klidne nozky" }, CancellationToken.None);

        result.Should().Equal("MAS009");
    }

    [Fact]
    public async Task MatchesWhenNameIsInsideTag()
    {
        var (matcher, _) = Create(("SER001", "Bisabolol sérum"));

        var result = await matcher.MatchFamiliesAsync(new[] { "bisabolol sérum na noc" }, CancellationToken.None);

        result.Should().Equal("SER001");
    }

    [Fact]
    public async Task ReturnsEachFamilyOnce()
    {
        var (matcher, _) = Create(("MAS009", "Klidné nožky 50 ml"), ("MAS0091", "Klidné nožky 100 ml"));

        var result = await matcher.MatchFamiliesAsync(new[] { "klidné nožky" }, CancellationToken.None);

        result.Should().Equal("MAS009");
    }

    [Fact]
    public async Task IgnoresTagHittingMoreThanFiveFamilies()
    {
        var (matcher, _) = Create(
            Enumerable.Range(1, 6).Select(i => ($"KRM00{i}", $"Krém číslo {i}")).ToArray());

        var result = await matcher.MatchFamiliesAsync(new[] { "krém" }, CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownTag_ReturnsEmpty()
    {
        var (matcher, _) = Create(("MAS009", "Klidné nožky 50 ml"));

        var result = await matcher.MatchFamiliesAsync(new[] { "neexistující produkt" }, CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyTags_DoesNotLoadCache()
    {
        var (matcher, cache) = Create(("MAS009", "Klidné nožky 50 ml"));

        var result = await matcher.MatchFamiliesAsync(Array.Empty<string>(), CancellationToken.None);

        result.Should().BeEmpty();
        cache.Verify(c => c.GetProductLookupAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
