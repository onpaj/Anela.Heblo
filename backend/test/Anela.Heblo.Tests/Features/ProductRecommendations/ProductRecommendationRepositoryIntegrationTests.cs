using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Persistence;
using Anela.Heblo.Persistence.ProductRecommendations;
using Anela.Heblo.Tests.Common;
using DotNet.Testcontainers.Configurations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

[Trait("Category", "Integration")]
public class ProductRecommendationRepositoryIntegrationTests : IAsyncLifetime
{
    static ProductRecommendationRepositoryIntegrationTests()
    {
        TestcontainersSettings.ResourceReaperEnabled = false;
    }

    private static readonly DateTime T1 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T2 = T1.AddHours(1);

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("pgvector/pgvector:pg16")
        .Build();

    private NpgsqlDataSource _dataSource = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        var builder = new NpgsqlDataSourceBuilder(_container.GetConnectionString());
        builder.UseVector();
        _dataSource = builder.Build();

        await using var setup = CreateContext();
        await setup.Database.ExecuteSqlRawAsync("CREATE EXTENSION IF NOT EXISTS vector;");
        await setup.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _dataSource.DisposeAsync();
        await _container.DisposeAsync();
    }

    private ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_dataSource)
            .AllowManyServiceProviders()
            .Options);

    private static ProductRecommendation Make(string key, DateTime at, string[]? keywords = null, bool deleted = false)
    {
        var entity = ProductRecommendation.Create(
            RecommendationKeyType.ProductFamily, key, "text", keywords, "user-1", "User", at);
        if (deleted)
            entity.SoftDelete("user-1", "User", at);
        return entity;
    }

    private async Task<int[]> SeedAsync(params ProductRecommendation[] entities)
    {
        await using var context = CreateContext();
        var repo = new ProductRecommendationRepository(context);
        foreach (var entity in entities)
            await repo.AddAsync(entity, CancellationToken.None);
        await repo.SaveChangesAsync(CancellationToken.None);
        return entities.Select(e => e.Id).ToArray();
    }

    [Fact]
    public async Task AddAndGetActiveByKey_RoundTripsKeywordsArray()
    {
        // Arrange
        await SeedAsync(Make("AKL001", T1, ["Alergie", "Citlivá pleť"]));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByKeyAsync(RecommendationKeyType.ProductFamily, "AKL001", CancellationToken.None);

        // Assert
        result.Should().ContainSingle().Which.Keywords.Should().Equal("Alergie", "Citlivá pleť");
    }

    [Fact]
    public async Task GetActiveByKey_ExcludesDeletedAndOtherKeys_NewestFirst()
    {
        // Arrange
        var ids = await SeedAsync(
            Make("AKL001", T1),
            Make("AKL001", T2),
            Make("AKL002", T2),
            Make("AKL001", T2, deleted: true));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByKeyAsync(RecommendationKeyType.ProductFamily, "AKL001", CancellationToken.None);

        // Assert
        result.Select(r => r.Id).Should().Equal(ids[1], ids[0]);
    }

    [Fact]
    public async Task GetActiveById_ReturnsNullForDeleted()
    {
        // Arrange
        var ids = await SeedAsync(Make("AKL001", T1), Make("AKL001", T1, deleted: true));

        // Act
        await using var readContext = CreateContext();
        var repo = new ProductRecommendationRepository(readContext);
        var active = await repo.GetActiveByIdAsync(ids[0], CancellationToken.None);
        var deleted = await repo.GetActiveByIdAsync(ids[1], CancellationToken.None);

        // Assert
        active.Should().NotBeNull();
        deleted.Should().BeNull();
    }

    [Fact]
    public async Task Update_PersistsReplacedTextAndKeywords()
    {
        // Arrange
        var ids = await SeedAsync(Make("AKL001", T1, ["Alergie"]));

        // Act
        await using (var writeContext = CreateContext())
        {
            var repo = new ProductRecommendationRepository(writeContext);
            var entity = await repo.GetActiveByIdAsync(ids[0], CancellationToken.None);
            entity!.Update("new text", ["Akné", "Suchá pleť"], "user-2", "Other", T2);
            await repo.SaveChangesAsync(CancellationToken.None);
        }

        // Assert
        await using var readContext = CreateContext();
        var reloaded = await new ProductRecommendationRepository(readContext)
            .GetActiveByIdAsync(ids[0], CancellationToken.None);
        reloaded!.Text.Should().Be("new text");
        reloaded.Keywords.Should().Equal("Akné", "Suchá pleť");
        reloaded.ModifiedAt.Should().Be(T2);
        reloaded.ModifiedByUserId.Should().Be("user-2");
    }

    [Fact]
    public async Task SoftDelete_PersistsAndHidesRecord()
    {
        // Arrange
        var ids = await SeedAsync(Make("AKL001", T1));

        // Act
        await using (var writeContext = CreateContext())
        {
            var repo = new ProductRecommendationRepository(writeContext);
            var entity = await repo.GetActiveByIdAsync(ids[0], CancellationToken.None);
            entity!.SoftDelete("user-2", "Other", T2);
            await repo.SaveChangesAsync(CancellationToken.None);
        }

        // Assert
        await using var readContext = CreateContext();
        var repoRead = new ProductRecommendationRepository(readContext);
        (await repoRead.GetActiveByIdAsync(ids[0], CancellationToken.None)).Should().BeNull();
        (await repoRead.GetActiveByKeyAsync(RecommendationKeyType.ProductFamily, "AKL001", CancellationToken.None))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task GetDistinctKeywords_DedupesCaseInsensitive_FiltersAndLimits()
    {
        // Arrange
        await SeedAsync(
            Make("AKL001", T1, ["Alergie", "suchá pleť"]),
            Make("AKL002", T1, ["alergie", "Akné"]),
            Make("AKL003", T1, ["Smazané"], deleted: true));

        // Act
        await using var readContext = CreateContext();
        var repo = new ProductRecommendationRepository(readContext);
        var all = await repo.GetDistinctKeywordsAsync(null, 20, CancellationToken.None);
        var filtered = await repo.GetDistinctKeywordsAsync("ALE", 20, CancellationToken.None);
        var limited = await repo.GetDistinctKeywordsAsync(null, 1, CancellationToken.None);

        // Assert
        all.Should().Equal("Akné", "Alergie", "suchá pleť");
        filtered.Should().Equal("Alergie");
        limited.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetActiveByKeywordsAsync_MatchesCaseInsensitively()
    {
        // Arrange
        await SeedAsync(Make("AKL001", T1, ["Atopická pokožka"]));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByKeywordsAsync(["atopická pokožka"], CancellationToken.None);

        // Assert
        result.Should().ContainSingle();
    }

    [Fact]
    public async Task GetActiveByKeywordsAsync_ExcludesDeleted()
    {
        // Arrange
        await SeedAsync(Make("AKL001", T1, ["Atopie"], deleted: true));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByKeywordsAsync(["atopie"], CancellationToken.None);

        // Assert
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetActiveByKeywordsAsync_OrdersNewestFirst()
    {
        // Arrange
        var ids = await SeedAsync(Make("AKL001", T1, ["Atopie"]), Make("AKL002", T2, ["Atopie"]));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByKeywordsAsync(["atopie"], CancellationToken.None);

        // Assert
        result.Select(r => r.Id).Should().Equal(ids[1], ids[0]);
    }

    [Fact]
    public async Task GetActiveByProductKeysAsync_ReturnsOnlyRequestedActiveFamilies()
    {
        // Arrange
        var ids = await SeedAsync(
            Make("ABC001", T1),
            Make("XYZ002", T1),
            Make("ABC001", T2, deleted: true));

        // Act
        await using var readContext = CreateContext();
        var result = await new ProductRecommendationRepository(readContext)
            .GetActiveByProductKeysAsync(RecommendationKeyType.ProductFamily, ["ABC001"], CancellationToken.None);

        // Assert
        result.Select(r => r.Id).Should().Equal(ids[0]);
    }
}
