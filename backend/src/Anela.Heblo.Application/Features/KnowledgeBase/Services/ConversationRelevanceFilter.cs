using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public class ConversationRelevanceFilter : IConversationRelevanceFilter
{
    private readonly IChatClient _chatClient;
    private readonly SmartsuppLearningOptions _options;

    public ConversationRelevanceFilter(IChatClient chatClient, IOptions<KnowledgeBaseOptions> options)
    {
        _chatClient = chatClient;
        _options = options.Value.SmartsuppLearning;
    }

    public async Task<bool> IsAdviceAsync(string transcript, CancellationToken ct = default)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.User, _options.RelevancePrompt + "\n" + transcript)
        };
        var chatOptions = new ChatOptions { ModelId = _options.RelevanceModel };

        var response = await _chatClient.GetResponseAsync(messages, chatOptions, ct);
        var answer = (response.Text ?? string.Empty).Trim().ToUpperInvariant();
        return !answer.StartsWith("NE", StringComparison.Ordinal);
    }
}
