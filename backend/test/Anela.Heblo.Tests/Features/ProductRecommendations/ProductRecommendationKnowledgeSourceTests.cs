using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Infrastructure;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

public class ProductRecommendationKnowledgeSourceTests
{
    private readonly Mock<IProductRecommendationRepository> _repo = new();
    private readonly ProductRecommendationKnowledgeSource _source;

    public ProductRecommendationKnowledgeSourceTests()
    {
        _source = new ProductRecommendationKnowledgeSource(_repo.Object);
    }

    private static ProductRecommendation Row(int id, string key, params string[] keywords) => new()
    {
        Id = id,
        KeyType = RecommendationKeyType.ProductFamily,
        ProductKey = key,
        Text = $"text {id}",
        Keywords = keywords.ToList(),
    };

    private void SetupProducts(params ProductRecommendation[] rows) =>
        _repo.Setup(r => r.GetActiveByProductKeysAsync(
                RecommendationKeyType.ProductFamily, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

    private void SetupKeywords(params ProductRecommendation[] rows) =>
        _repo.Setup(r => r.GetActiveByKeywordsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

    [Fact]
    public async Task FindAsync_PutsProductMatchesBeforeTagMatches()
    {
        // Arrange
        SetupKeywords(Row(1, "TAG001", "atopie"));
        SetupProducts(Row(2, "ABC001"));

        // Act
        var result = await _source.FindAsync(["atopie"], ["ABC001"], 10, CancellationToken.None);

        // Assert
        result.Select(r => r.Id).Should().Equal(2, 1);
        result[0].MatchedOn.Should().Be(RecommendationMatchKind.Product);
        result[0].MatchedValue.Should().Be("ABC001");
        result[1].MatchedOn.Should().Be(RecommendationMatchKind.Tag);
    }

    [Fact]
    public async Task FindAsync_DeduplicatesByIdKeepingProductMatch()
    {
        // Arrange
        var row = Row(1, "ABC001", "atopie");
        SetupKeywords(row);
        SetupProducts(row);

        // Act
        var result = await _source.FindAsync(["atopie"], ["ABC001"], 10, CancellationToken.None);

        // Assert
        result.Should().ContainSingle().Which.MatchedOn.Should().Be(RecommendationMatchKind.Product);
    }

    [Fact]
    public async Task FindAsync_CapsAtLimit()
    {
        // Arrange
        SetupProducts(Enumerable.Range(1, 12).Select(i => Row(i, "ABC001")).ToArray());

        // Act
        var result = await _source.FindAsync([], ["ABC001"], 10, CancellationToken.None);

        // Assert
        result.Should().HaveCount(10);
    }

    [Fact]
    public async Task FindAsync_TagMatchReportsTheMatchingTag()
    {
        // Arrange
        SetupKeywords(Row(1, "ABC001", "Atopie"));

        // Act
        var result = await _source.FindAsync(["akné", "atopie"], [], 10, CancellationToken.None);

        // Assert
        result.Should().ContainSingle().Which.MatchedValue.Should().Be("atopie");
    }

    [Fact]
    public async Task FindAsync_TagMatchWithoutCaseInsensitiveMatch_FallsBackToStoredKeyword()
    {
        // Arrange: the database matched the row but .NET ordinal comparison finds no tag
        SetupKeywords(Row(1, "ABC001", "Jiné slovo"));

        // Act
        var result = await _source.FindAsync(["atopie"], [], 10, CancellationToken.None);

        // Assert
        result.Should().ContainSingle().Which.MatchedValue.Should().Be("Jiné slovo");
    }

    [Fact]
    public async Task FindAsync_EmptyInputs_DoesNotQuery()
    {
        // Act
        var result = await _source.FindAsync([], [], 10, CancellationToken.None);

        // Assert
        result.Should().BeEmpty();
        _repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetVocabularyAsync_ReturnsLowercasedDistinct()
    {
        // Arrange
        _repo.Setup(r => r.GetDistinctKeywordsAsync(null, 1000, It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Atopie", "atopie", "Akné"]);

        // Act
        var result = await _source.GetVocabularyAsync(CancellationToken.None);

        // Assert
        result.Should().Equal("atopie", "akné");
    }
}
