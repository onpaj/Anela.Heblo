using System.Globalization;
using Anela.Heblo.Application.Features.Smartsupp.Contracts;
using Anela.Heblo.Application.Features.Smartsupp.UseCases.GenerateDraftReply;
using Anela.Heblo.Domain.Features.Smartsupp;

namespace Anela.Heblo.Application.Features.Smartsupp.Infrastructure;

internal sealed class SmartsuppConversationExportSource : ISmartsuppConversationExportSource
{
    private readonly ISmartsuppRepository _repository;

    public SmartsuppConversationExportSource(ISmartsuppRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<SmartsuppSettledConversation>> ListSettledConversationsAsync(
        DateTime lastMessageBeforeUtc, CancellationToken cancellationToken)
    {
        var refs = await _repository.ListSettledConversationRefsAsync(lastMessageBeforeUtc, cancellationToken);
        return refs
            .Select(r => new SmartsuppSettledConversation
            {
                ConversationId = r.Id,
                LastMessageAt = r.LastMessageAt,
            })
            .ToList();
    }

    public async Task<string?> BuildTranscriptAsync(string conversationId, CancellationToken cancellationToken)
    {
        var conversation = await _repository.GetConversationAsync(conversationId, cancellationToken);
        if (conversation is null)
            return null;

        var body = TranscriptPiiMasker.Mask(ConversationTranscriptBuilder.Build(conversation.Messages));
        if (string.IsNullOrEmpty(body))
            return null;

        var date = (conversation.LastMessageAt ?? conversation.CreatedAt)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"Konverzace Smartsupp {conversation.Id} ({date})\n{body}";
    }
}
