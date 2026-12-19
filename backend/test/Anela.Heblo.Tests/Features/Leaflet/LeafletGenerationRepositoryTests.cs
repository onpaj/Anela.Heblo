using Anela.Heblo.Domain.Features.Leaflet;
using Anela.Heblo.Persistence;
using Anela.Heblo.Persistence.Features.Leaflet;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anela.Heblo.Tests.Features.Leaflet;

public class LeafletGenerationRepositoryTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly LeafletGenerationRepository _repository;

    public LeafletGenerationRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: $"LeafletGenerationRepositoryTests_{Guid.NewGuid()}")
            .Options;

        _context = new ApplicationDbContext(options);
        _repository = new LeafletGenerationRepository(_context);
    }

    [Fact]
    public async Task UpdateFeedbackAsync_returns_NotFound_when_generation_missing()
    {
        // Act
        var result = await _repository.UpdateFeedbackAsync(
            Guid.NewGuid(), precisionScore: 4, styleScore: 5, comment: "x", default);

        // Assert
        Assert.Equal(UpdateFeedbackResult.NotFound, result);
    }

    [Fact]
    public async Task UpdateFeedbackAsync_returns_AlreadySubmitted_when_score_already_present()
    {
        // Arrange
        var generation = new LeafletGeneration
        {
            Id = Guid.NewGuid(),
            Topic = "X",
            UserId = "u1",
            PrecisionScore = 3,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _context.LeafletGenerations.Add(generation);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.UpdateFeedbackAsync(
            generation.Id, precisionScore: 4, styleScore: 5, comment: "x", default);

        // Assert
        Assert.Equal(UpdateFeedbackResult.AlreadySubmitted, result);
    }

    [Fact]
    public async Task UpdateFeedbackAsync_persists_scores_and_comment_then_returns_Updated()
    {
        // Arrange
        var generation = new LeafletGeneration
        {
            Id = Guid.NewGuid(),
            Topic = "X",
            UserId = "u1",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _context.LeafletGenerations.Add(generation);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // Act
        var result = await _repository.UpdateFeedbackAsync(
            generation.Id, precisionScore: 4, styleScore: 5, comment: "great", default);

        // Assert
        Assert.Equal(UpdateFeedbackResult.Updated, result);

        _context.ChangeTracker.Clear();
        var reloaded = await _context.LeafletGenerations.FindAsync(generation.Id);
        Assert.Equal(4, reloaded!.PrecisionScore);
        Assert.Equal(5, reloaded.StyleScore);
        Assert.Equal("great", reloaded.FeedbackComment);
    }

    [Fact]
    public async Task GetGenerationStatsAsync_returns_zeroed_stats_when_table_is_empty()
    {
        // Act
        var stats = await _repository.GetGenerationStatsAsync(default);

        // Assert
        Assert.Equal(0, stats.TotalGenerations);
        Assert.Equal(0, stats.TotalWithFeedback);
        Assert.Null(stats.AvgPrecisionScore);
        Assert.Null(stats.AvgStyleScore);
    }

    [Fact]
    public async Task GetGenerationStatsAsync_returns_zero_with_feedback_and_null_averages_when_no_rows_have_feedback()
    {
        // Arrange
        _context.LeafletGenerations.AddRange(
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = null,
                StyleScore = null,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = null,
                StyleScore = null,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = null,
                StyleScore = null,
            });
        await _context.SaveChangesAsync();

        // Act
        var stats = await _repository.GetGenerationStatsAsync(default);

        // Assert
        Assert.Equal(3, stats.TotalGenerations);
        Assert.Equal(0, stats.TotalWithFeedback);
        Assert.Null(stats.AvgPrecisionScore);
        Assert.Null(stats.AvgStyleScore);
    }

    [Fact]
    public async Task GetGenerationStatsAsync_computes_correct_totals_and_averages_for_mixed_feedback_rows()
    {
        // Arrange
        _context.LeafletGenerations.AddRange(
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = 4,
                StyleScore = 5,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = 2,
                StyleScore = 3,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = null,
                StyleScore = null,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = 5,
                StyleScore = null,
            },
            new LeafletGeneration
            {
                Id = Guid.NewGuid(),
                Topic = "X",
                UserId = "u1",
                CreatedAt = DateTimeOffset.UtcNow,
                PrecisionScore = null,
                StyleScore = 1,
            });
        await _context.SaveChangesAsync();

        // Act
        var stats = await _repository.GetGenerationStatsAsync(default);

        // Assert
        Assert.Equal(5, stats.TotalGenerations);
        Assert.Equal(4, stats.TotalWithFeedback);
        Assert.Equal((4 + 2 + 5) / 3.0, stats.AvgPrecisionScore);
        Assert.Equal((5 + 3 + 1) / 3.0, stats.AvgStyleScore);
    }

    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private async Task SeedFeedbackMixAsync()
    {
        _context.LeafletGenerations.AddRange(
            NewGeneration("both", precision: 4, style: 5, minutesOffset: 0),
            NewGeneration("precision-only", precision: 3, style: null, minutesOffset: 1),
            NewGeneration("style-only", precision: null, style: 2, minutesOffset: 2),
            NewGeneration("none-1", precision: null, style: null, minutesOffset: 3),
            NewGeneration("none-2", precision: null, style: null, minutesOffset: 4));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task SeedSortableAsync()
    {
        // Score orders intentionally differ from each other and from CreatedAt order,
        // so all six key/direction combinations produce distinct sequences.
        _context.LeafletGenerations.AddRange(
            NewGeneration("A", precision: 2, style: 5, minutesOffset: 0),
            NewGeneration("B", precision: 5, style: 1, minutesOffset: 1),
            NewGeneration("C", precision: 1, style: 3, minutesOffset: 2));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private static LeafletGeneration NewGeneration(string topic, int? precision, int? style, int minutesOffset) => new()
    {
        Id = Guid.NewGuid(),
        Topic = topic,
        UserId = "u1",
        CreatedAt = BaseTime.AddMinutes(minutesOffset),
        PrecisionScore = precision,
        StyleScore = style,
    };

    [Fact]
    public async Task GetGenerationsPagedAsync_hasFeedback_true_returns_rows_with_either_score()
    {
        // Arrange
        await SeedFeedbackMixAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: true, userId: null, sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(3, total);
        Assert.Equal(new[] { "both", "precision-only", "style-only" }, items.Select(g => g.Topic));
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_hasFeedback_false_returns_only_rows_with_no_scores_at_all()
    {
        // Arrange
        await SeedFeedbackMixAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: false, userId: null, sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert — rows with only one of the two scores must NOT be treated as "no feedback"
        Assert.Equal(2, total);
        Assert.Equal(new[] { "none-1", "none-2" }, items.Select(g => g.Topic));
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_hasFeedback_null_returns_all_rows()
    {
        // Arrange
        await SeedFeedbackMixAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: null, userId: null, sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(5, total);
        Assert.Equal(
            new[] { "both", "precision-only", "style-only", "none-1", "none-2" },
            items.Select(g => g.Topic));
    }

    [Theory]
    [InlineData("PrecisionScore", false, new[] { "C", "A", "B" })]
    [InlineData("PrecisionScore", true, new[] { "B", "A", "C" })]
    [InlineData("StyleScore", false, new[] { "B", "C", "A" })]
    [InlineData("StyleScore", true, new[] { "A", "C", "B" })]
    [InlineData("CreatedAt", false, new[] { "A", "B", "C" })]
    [InlineData("CreatedAt", true, new[] { "C", "B", "A" })]
    [InlineData("Unknown", false, new[] { "A", "B", "C" })]
    [InlineData("Unknown", true, new[] { "C", "B", "A" })]
    public async Task GetGenerationsPagedAsync_orders_by_requested_key_and_direction(
        string sortBy, bool descending, string[] expectedTopics)
    {
        // Arrange
        await SeedSortableAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: null, userId: null, sortBy: sortBy, descending: descending,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(3, total);
        Assert.Equal(expectedTopics, items.Select(g => g.Topic));
    }

    private async Task SeedMultiUserAsync()
    {
        var u1First = NewGeneration("u1-first", precision: null, style: null, minutesOffset: 0);
        var u2Only = NewGeneration("u2-only", precision: null, style: null, minutesOffset: 1);
        u2Only.UserId = "u2";
        var u1Second = NewGeneration("u1-second", precision: 4, style: null, minutesOffset: 2);
        _context.LeafletGenerations.AddRange(u1First, u2Only, u1Second);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_userId_filter_returns_only_that_users_rows()
    {
        // Arrange
        await SeedMultiUserAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: null, userId: "u1", sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(2, total);
        Assert.Equal(new[] { "u1-first", "u1-second" }, items.Select(g => g.Topic));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetGenerationsPagedAsync_blank_userId_does_not_filter(string? userId)
    {
        // Arrange
        await SeedMultiUserAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: null, userId: userId, sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(3, total);
        Assert.Equal(new[] { "u1-first", "u2-only", "u1-second" }, items.Select(g => g.Topic));
    }

    [Fact]
    public async Task GetGenerationsPagedAsync_combines_userId_and_hasFeedback_filters()
    {
        // Arrange
        await SeedMultiUserAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: false, userId: "u1", sortBy: "CreatedAt", descending: false,
            page: 1, pageSize: 50, default);

        // Assert
        Assert.Equal(1, total);
        Assert.Equal(new[] { "u1-first" }, items.Select(g => g.Topic));
    }

    [Theory]
    [InlineData(1, new[] { "both", "precision-only" })]
    [InlineData(2, new[] { "style-only", "none-1" })]
    [InlineData(3, new[] { "none-2" })]
    [InlineData(4, new string[0])]
    public async Task GetGenerationsPagedAsync_pages_results_and_reports_total_before_paging(
        int page, string[] expectedTopics)
    {
        // Arrange
        await SeedFeedbackMixAsync();

        // Act
        var (items, total) = await _repository.GetGenerationsPagedAsync(
            hasFeedback: null, userId: null, sortBy: "CreatedAt", descending: false,
            page: page, pageSize: 2, default);

        // Assert
        Assert.Equal(5, total);
        Assert.Equal(expectedTopics, items.Select(g => g.Topic));
    }

    public void Dispose()
    {
        _context.Dispose();
    }
}
