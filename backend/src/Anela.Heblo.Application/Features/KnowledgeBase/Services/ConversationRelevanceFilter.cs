using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Services;

public class ConversationRelevanceFilter : IConversationRelevanceFilter
{
    private const int MaxOutputTokens = 5;
    private const int MaxTranscriptChars = 20_000;

    private readonly IChatClient _chatClient;
    private readonly SmartsuppLearningOptions _options;

    public ConversationRelevanceFilter(IChatClient chatClient, IOptions<KnowledgeBaseOptions> options)
    {
        _chatClient = chatClient;
        _options = options.Value.SmartsuppLearning;
    }

    public async Task<bool> IsAdviceAsync(string transcript, CancellationToken ct = default)
    {
        var clipped = transcript.Length > MaxTranscriptChars ? transcript[..MaxTranscriptChars] : transcript;
        var messages = new List<ChatMessage>
        {
            new(ChatRole.User, _options.RelevancePrompt + "\n" + clipped)
        };
        var chatOptions = new ChatOptions { ModelId = _options.RelevanceModel, MaxOutputTokens = MaxOutputTokens };

        var response = await _chatClient.GetResponseAsync(messages, chatOptions, ct);
        var firstWord = new string((response.Text ?? string.Empty)
            .SkipWhile(c => !char.IsLetter(c))
            .TakeWhile(char.IsLetter)
            .ToArray()).ToUpperInvariant();
        return firstWord != "NE";
    }
}
