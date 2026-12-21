using Anela.Heblo.Domain.Features.Leaflet;
using Anela.Heblo.Persistence;
using Anela.Heblo.Persistence.Features.Leaflet;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Tests.Persistence.Features.Leaflet;

public class LeafletGenerationRepositoryTests : IDisposable
{
    private readonly DbContextOptions<ApplicationDbContext> _options;
    private readonly ApplicationDbContext _context;
    private readonly LeafletGenerationRepository _repository;

    public LeafletGenerationRepositoryTests()
    {
        _options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(_options);
        _context.Database.EnsureCreated();
        _repository = new LeafletGenerationRepository(_context);
    }

    public void Dispose() => _context.Dispose();

    private static LeafletGeneration NewGeneration(int? precision = null, int? style = null, string? comment = null) => new()
    {
        Id = Guid.NewGuid(),
        Topic = "topic",
        Audience = "audience",
        Length = "short",
        FinalMarkdown = "# md",
        CreatedAt = DateTimeOffset.UtcNow,
        PrecisionScore = precision,
        StyleScore = style,
        FeedbackComment = comment,
    };

    private async Task SeedAsync(params LeafletGeneration[] generations)
    {
        _context.LeafletGenerations.AddRange(generations);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task<LeafletGeneration> ReloadAsync(Guid id)
    {
        using var ctx = new ApplicationDbContext(_options);
        return await ctx.LeafletGenerations.AsNoTracking().SingleAsync(g => g.Id == id);
    }

    [Fact]
    public async Task UpdateFeedbackAsync_MissingId_ReturnsNotFound()
    {
        var result = await _repository.UpdateFeedbackAsync(Guid.NewGuid(), 4, 5, "c", CancellationToken.None);

        result.Should().Be(UpdateFeedbackResult.NotFound);
    }

    [Fact]
    public async Task UpdateFeedbackAsync_ExistingPrecisionScore_ReturnsAlreadySubmittedAndKeepsScores()
    {
        var generation = NewGeneration(precision: 3, style: null, comment: "orig");
        await SeedAsync(generation);

        var result = await _repository.UpdateFeedbackAsync(generation.Id, 5, 5, "new", CancellationToken.None);

        result.Should().Be(UpdateFeedbackResult.AlreadySubmitted);
        var stored = await ReloadAsync(generation.Id);
        stored.PrecisionScore.Should().Be(3);
        stored.StyleScore.Should().BeNull();
        stored.FeedbackComment.Should().Be("orig");
    }

    [Fact]
    public async Task UpdateFeedbackAsync_ExistingStyleScore_ReturnsAlreadySubmittedAndKeepsScores()
    {
        var generation = NewGeneration(precision: null, style: 2, comment: "orig");
        await SeedAsync(generation);

        var result = await _repository.UpdateFeedbackAsync(generation.Id, 5, 5, "new", CancellationToken.None);

        result.Should().Be(UpdateFeedbackResult.AlreadySubmitted);
        var stored = await ReloadAsync(generation.Id);
        stored.PrecisionScore.Should().BeNull();
        stored.StyleScore.Should().Be(2);
        stored.FeedbackComment.Should().Be("orig");
    }

    [Fact]
    public async Task UpdateFeedbackAsync_CleanGeneration_ReturnsUpdatedAndPersistsFields()
    {
        var generation = NewGeneration();
        await SeedAsync(generation);

        var result = await _repository.UpdateFeedbackAsync(generation.Id, 4, 5, "great", CancellationToken.None);

        result.Should().Be(UpdateFeedbackResult.Updated);
        var stored = await ReloadAsync(generation.Id);
        stored.PrecisionScore.Should().Be(4);
        stored.StyleScore.Should().Be(5);
        stored.FeedbackComment.Should().Be("great");
    }

    private async Task<(LeafletGeneration none, LeafletGeneration precision, LeafletGeneration style, LeafletGeneration both)> SeedMixedAsync()
    {
        var none = NewGeneration();
        var precision = NewGeneration(precision: 3);
        var style = NewGeneration(style: 4);
        var both = NewGeneration(precision: 5, style: 5);
        await SeedAsync(none, precision, style, both);
        return (none, precision, style, both);
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_HasFeedbackFalse_ReturnsOnlyRecordsWithBothScoresNull()
    {
        var (none, _, _, _) = await SeedMixedAsync();

        var (items, total) = await _repository.GetGenerationsPagedAsync(
            false, null, "CreatedAt", true, 1, 50, CancellationToken.None);

        total.Should().Be(1);
        items.Select(i => i.Id).Should().BeEquivalentTo(new[] { none.Id });
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_HasFeedbackTrue_ReturnsRecordsWithAnyScore()
    {
        var (_, precision, style, both) = await SeedMixedAsync();

        var (items, total) = await _repository.GetGenerationsPagedAsync(
            true, null, "CreatedAt", true, 1, 50, CancellationToken.None);

        total.Should().Be(3);
        items.Select(i => i.Id).Should().BeEquivalentTo(new[] { precision.Id, style.Id, both.Id });
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_HasFeedbackNull_ReturnsAllRecords()
    {
        await SeedMixedAsync();

        var (items, total) = await _repository.GetGenerationsPagedAsync(
            null, null, "CreatedAt", true, 1, 50, CancellationToken.None);

        total.Should().Be(4);
        items.Should().HaveCount(4);
    }
}
