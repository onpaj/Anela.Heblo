using Anela.Heblo.Domain.Features.ProductRecommendations;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

public class ProductRecommendationTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);

    private static ProductRecommendation NewRecommendation() =>
        ProductRecommendation.Create(
            RecommendationKeyType.ProductFamily, "AKL001", "Text", new[] { "a" }, "u1", "Jana", T0);

    [Fact]
    public void Create_TrimsAndUppercasesKey_TrimsText()
    {
        var rec = ProductRecommendation.Create(
            RecommendationKeyType.ProductFamily, " akl001 ", "  Vhodné pro alergiky ", null, "u1", "Jana", T0);

        rec.ProductKey.Should().Be("AKL001");
        rec.Text.Should().Be("Vhodné pro alergiky");
        rec.Keywords.Should().BeEmpty();
        rec.CreatedAt.Should().Be(T0);
        rec.CreatedByUserId.Should().Be("u1");
        rec.CreatedByUsername.Should().Be("Jana");
        rec.ModifiedAt.Should().BeNull();
        rec.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void NormalizeKeywords_TrimsDropsEmptyAndDedupesCaseInsensitive()
    {
        var result = ProductRecommendation.NormalizeKeywords(
            new[] { " Alergie ", "alergie", "", "  ", "Citlivá pleť" });

        result.Should().Equal("Alergie", "Citlivá pleť");
    }

    [Fact]
    public void ValidateKeywords_RejectsTooLongAndTooMany()
    {
        ProductRecommendation.ValidateKeywords(new[] { new string('a', 51) }).Should().Be("keyword_too_long");

        var twentyOne = Enumerable.Range(1, 21).Select(i => $"k{i}").ToList();
        ProductRecommendation.ValidateKeywords(twentyOne).Should().Be("too_many_keywords");
        ProductRecommendation.ValidateKeywords(twentyOne.Take(20)).Should().BeNull();

        var withDuplicates = Enumerable.Range(1, 19).Select(i => $"k{i}").Concat(new[] { "K1", "k2" }).ToList();
        withDuplicates.Should().HaveCount(21);
        ProductRecommendation.ValidateKeywords(withDuplicates).Should().BeNull();
    }

    [Fact]
    public void ValidateText_RejectsEmptyAndTooLong()
    {
        ProductRecommendation.ValidateText("   ").Should().Be("text_required");
        ProductRecommendation.ValidateText(null).Should().Be("text_required");
        ProductRecommendation.ValidateText(new string('a', 4001)).Should().Be("text_too_long");
        ProductRecommendation.ValidateText(new string('a', 4000)).Should().BeNull();
    }

    [Fact]
    public void Create_Throws_OnInvalidText()
    {
        var act = () => ProductRecommendation.Create(
            RecommendationKeyType.ProductFamily, "AKL001", "", null, "u1", "Jana", T0);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Update_SetsModifiedFields_KeepsCreatedFields()
    {
        var rec = NewRecommendation();
        var later = T0.AddHours(1);

        rec.Update("  New text ", new[] { " x ", "X", "y" }, "u2", "Petr", later);

        rec.Text.Should().Be("New text");
        rec.Keywords.Should().Equal("x", "y");
        rec.ModifiedAt.Should().Be(later);
        rec.ModifiedByUserId.Should().Be("u2");
        rec.ModifiedByUsername.Should().Be("Petr");
        rec.CreatedAt.Should().Be(T0);
        rec.CreatedByUserId.Should().Be("u1");
        rec.CreatedByUsername.Should().Be("Jana");
    }

    [Fact]
    public void SoftDelete_SetsDeletedFields()
    {
        var rec = NewRecommendation();
        var later = T0.AddHours(2);

        rec.SoftDelete("u3", "Karel", later);

        rec.IsDeleted.Should().BeTrue();
        rec.DeletedAt.Should().Be(later);
        rec.DeletedByUserId.Should().Be("u3");
        rec.DeletedByUsername.Should().Be("Karel");
    }
}
