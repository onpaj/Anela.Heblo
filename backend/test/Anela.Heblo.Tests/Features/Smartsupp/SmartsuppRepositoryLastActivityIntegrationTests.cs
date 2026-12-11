using Anela.Heblo.Domain.Features.Smartsupp;
using Anela.Heblo.Persistence;
using Anela.Heblo.Tests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Anela.Heblo.Tests.Features.Smartsupp;

/// <summary>
/// Runs the settled-conversation query and the conversation upsert against a real Postgres.
/// In prod <c>LastMessageAt</c> is NULL on every conversation, so candidate selection must
/// derive last activity from the stored messages.
/// </summary>
[Collection("PostgresIntegration")]
[Trait("Category", "Integration")]
public class SmartsuppRepositoryLastActivityIntegrationTests : IAsyncLifetime
{
    private static readonly DateTime Cutoff = new(2026, 11, 10, 0, 0, 0);

    private readonly PostgresSharedContainerFixture _fixture;
    private ApplicationDbContext _context = null!;
    private string _connectionString = null!;

    public SmartsuppRepositoryLastActivityIntegrationTests(PostgresSharedContainerFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _connectionString = await _fixture.CreateDatabaseAsync("smartsupp");
        _context = NewContext();
        await CreateSmartsuppSchemaAsync();
    }

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Fact]
    public async Task ListSettledConversationRefsAsync_UsesNewestMessage_WhenLastMessageAtIsNull()
    {
        // Arrange
        _context.SmartsuppConversations.AddRange(
            Conversation("c-quiet", lastMessageAt: null),
            Conversation("c-active", lastMessageAt: null),
            Conversation("c-stale-field", lastMessageAt: new DateTime(2026, 11, 1)),
            Conversation("c-no-messages", lastMessageAt: new DateTime(2026, 11, 2)),
            Conversation("c-empty", lastMessageAt: null));
        _context.SmartsuppMessages.AddRange(
            Message("m1", "c-quiet", new DateTime(2026, 11, 3, 9, 0, 0)),
            Message("m2", "c-quiet", new DateTime(2026, 11, 3, 9, 5, 0)),
            Message("m3", "c-active", new DateTime(2026, 11, 4)),
            Message("m4", "c-active", new DateTime(2026, 11, 20)),
            Message("m5", "c-stale-field", new DateTime(2026, 11, 15)));
        await _context.SaveChangesAsync();
        var repo = SmartsuppRepositoryTestFactory.New(NewContext());

        // Act
        var result = await repo.ListSettledConversationRefsAsync(Cutoff, CancellationToken.None);

        // Assert
        result.Should().Equal(
            new SettledConversationRef("c-no-messages", new DateTime(2026, 11, 2)),
            new SettledConversationRef("c-quiet", new DateTime(2026, 11, 3, 9, 5, 0)));
    }

    [Fact]
    public async Task UpsertConversationAsync_KeepsStoredLastMessageAt_WhenIncomingIsNull()
    {
        // Arrange: the upsert is raw SQL, so its DateTimes must be Utc, as the webhook mapper sends them.
        var stored = Utc(new DateTime(2026, 11, 3, 9, 5, 0));
        var first = AsUtc(Conversation("c-1", lastMessageAt: stored));
        await SmartsuppRepositoryTestFactory.New(NewContext()).UpsertConversationAsync(first, CancellationToken.None);
        var later = AsUtc(Conversation("c-1", lastMessageAt: null));
        later.UpdatedAt = first.UpdatedAt.AddMinutes(1);

        // Act
        await SmartsuppRepositoryTestFactory.New(NewContext()).UpsertConversationAsync(later, CancellationToken.None);

        // Assert
        await using var verify = NewContext();
        var row = await verify.SmartsuppConversations.AsNoTracking().SingleAsync(c => c.Id == "c-1");
        row.LastMessageAt.Should().Be(stored);
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_connectionString)
            .AllowManyServiceProviders()
            .Options);

    /// <summary>
    /// Creates only the Smartsupp tables, taken from the EF model so they match production.
    /// The full script can't run here: it installs the vector extension that postgres:16 lacks.
    /// </summary>
    private async Task CreateSmartsuppSchemaAsync()
    {
        var statements = _context.Database.GenerateCreateScript()
            .Split(";" + Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s.Contains("\"Smartsupp", StringComparison.Ordinal)
                        && (s.Contains("CREATE TABLE", StringComparison.Ordinal)
                            || s.Contains("CREATE INDEX", StringComparison.Ordinal)
                            || s.Contains("CREATE UNIQUE INDEX", StringComparison.Ordinal)));

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.Join(";" + Environment.NewLine, statements) + ";";
        await cmd.ExecuteNonQueryAsync();
    }

    private static SmartsuppConversation Conversation(string id, DateTime? lastMessageAt) => new()
    {
        Id = id,
        Status = SmartsuppConversationStatus.Resolved,
        LastMessageAt = lastMessageAt,
        CreatedAt = new DateTime(2026, 10, 1),
        UpdatedAt = new DateTime(2026, 10, 1),
        SyncedAt = new DateTime(2026, 10, 1),
    };

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static SmartsuppConversation AsUtc(SmartsuppConversation conversation)
    {
        conversation.CreatedAt = Utc(conversation.CreatedAt);
        conversation.UpdatedAt = Utc(conversation.UpdatedAt);
        conversation.SyncedAt = Utc(conversation.SyncedAt);
        return conversation;
    }

    private static SmartsuppMessage Message(string id, string conversationId, DateTime createdAt) => new()
    {
        Id = id,
        ConversationId = conversationId,
        AuthorType = SmartsuppMessageAuthorType.Visitor,
        Content = "text",
        CreatedAt = createdAt,
        UpdatedAt = createdAt,
    };
}
