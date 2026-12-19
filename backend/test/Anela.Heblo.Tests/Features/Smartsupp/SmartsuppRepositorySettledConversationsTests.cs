using Anela.Heblo.Domain.Features.Smartsupp;
using Anela.Heblo.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anela.Heblo.Tests.Features.Smartsupp;

public class SmartsuppRepositorySettledConversationsTests
{
    private static ApplicationDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static SmartsuppConversation Make(string id, SmartsuppConversationStatus status, DateTime? lastMessageAt)
    {
        var anchor = lastMessageAt ?? new DateTime(2026, 1, 1);
        return new SmartsuppConversation
        {
            Id = id,
            Status = status,
            LastMessageAt = lastMessageAt,
            CreatedAt = anchor.AddHours(-1),
            UpdatedAt = anchor,
            SyncedAt = anchor,
        };
    }

    [Fact]
    public async Task ListSettledConversationRefsAsync_ReturnsOnlyConversationsQuietBeforeCutoff_AnyStatus()
    {
        // Arrange
        await using var db = NewContext();
        var cutoff = new DateTime(2026, 11, 10, 0, 0, 0);
        db.SmartsuppConversations.AddRange(
            Make("c-resolved", SmartsuppConversationStatus.Resolved, new DateTime(2026, 11, 3)),
            Make("c-open", SmartsuppConversationStatus.Open, new DateTime(2026, 11, 1)),
            Make("c-pending", SmartsuppConversationStatus.Pending, new DateTime(2026, 11, 5)),
            Make("c-recent", SmartsuppConversationStatus.Open, new DateTime(2026, 11, 20)),
            Make("c-null", SmartsuppConversationStatus.Open, null));
        await db.SaveChangesAsync();
        var repo = SmartsuppRepositoryTestFactory.New(db);

        // Act
        var result = await repo.ListSettledConversationRefsAsync(cutoff, CancellationToken.None);

        // Assert
        result.Select(r => r.Id).Should().Equal("c-open", "c-resolved", "c-pending");
        result[0].LastMessageAt.Should().Be(new DateTime(2026, 11, 1));
    }
}
