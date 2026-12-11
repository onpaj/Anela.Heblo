namespace Anela.Heblo.Application.Features.Smartsupp.Contracts;

/// <summary>
/// Smartsupp-owned read-only export of settled chats, consumed by the KnowledgeBase learning job.
/// Transcripts leave out the structured contact fields (name, e-mail, phone) and mask e-mail
/// addresses, 9-digit phone numbers and postal addresses in their common written forms typed into
/// messages (see TranscriptPiiMasker). A street with a plain house number and no town or "ul."
/// prefix, and personal names on their own, are not detected and pass through.
/// </summary>
public interface ISmartsuppConversationExportSource
{
    /// <summary>Conversations (any status) whose last message is at or before the cutoff. Order is unspecified; callers sort.</summary>
    Task<IReadOnlyList<SmartsuppSettledConversation>> ListSettledConversationsAsync(
        DateTime lastMessageBeforeUtc, CancellationToken cancellationToken);

    /// <summary>Null when the conversation is unknown or has no message with text.</summary>
    Task<string?> BuildTranscriptAsync(string conversationId, CancellationToken cancellationToken);
}

public class SmartsuppSettledConversation
{
    public string ConversationId { get; set; } = string.Empty;
    public DateTime LastMessageAt { get; set; }
}
