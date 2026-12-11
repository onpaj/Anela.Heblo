namespace Anela.Heblo.Domain.Features.Smartsupp;

public sealed record OpenConversationRef(string Id, DateTime? LastMessageAt);

public sealed record SettledConversationRef(string Id, DateTime LastMessageAt);

public interface ISmartsuppRepository
{
    Task<(List<SmartsuppConversation> Items, int Total)> ListConversationsAsync(
        SmartsuppConversationStatus status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<SmartsuppConversation?> GetConversationAsync(
        string id,
        CancellationToken cancellationToken);

    /// <summary>
    /// Tracked, bare lookup by primary key (no Includes) — for callers that need to mutate the
    /// returned entity in place before calling UpsertConversationAsync/SaveChangesAsync. Use
    /// GetConversationAsync instead for read-only display (no-tracking, includes Messages/Contact).
    /// </summary>
    Task<SmartsuppConversation?> FindConversationByIdAsync(
        string conversationId,
        CancellationToken cancellationToken);

    Task UpsertContactAsync(
        SmartsuppContact contact,
        CancellationToken cancellationToken);

    Task BackfillConversationDenormFieldsAsync(
        SmartsuppContact contact,
        CancellationToken cancellationToken);

    Task<List<string>> ListOrphanContactConversationIdsAsync(
        CancellationToken cancellationToken);

    Task UpsertConversationAsync(
        SmartsuppConversation conversation,
        CancellationToken cancellationToken);

    Task UpsertMessagesAsync(
        string conversationId,
        List<SmartsuppMessage> messages,
        CancellationToken cancellationToken);

    Task<List<OpenConversationRef>> ListOpenConversationRefsAsync(
        CancellationToken cancellationToken);

    /// <summary>
    /// Conversations (any status) whose last activity is at or before the cutoff, oldest first.
    /// Last activity is the newest stored message's CreatedAt, falling back to
    /// <see cref="SmartsuppConversation.LastMessageAt"/> when no message is stored.
    /// Conversations with neither are excluded.
    /// </summary>
    Task<List<SettledConversationRef>> ListSettledConversationRefsAsync(
        DateTime lastMessageBeforeUtc,
        CancellationToken cancellationToken);

    Task<List<SmartsuppConversation>> ListConversationsForContactAsync(
        string contactId,
        string excludeConversationId,
        CancellationToken cancellationToken);

    Task MarkConversationResolvedAsync(
        string conversationId,
        DateTime finishedAt,
        DateTime syncedAt,
        CancellationToken cancellationToken);

    Task UpdateMessageDeliveryStatusAsync(
        string messageId,
        string status,
        DateTime? deliveredAt,
        CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task UpdateVisitorCacheAsync(
        string conversationId,
        string? userAgent,
        string? os,
        string? browser,
        string? browserVersion,
        int? visitsCount,
        DateTime fetchedAt,
        CancellationToken cancellationToken);

    Task<bool> ContactExistsAsync(string contactId, CancellationToken cancellationToken);
}
