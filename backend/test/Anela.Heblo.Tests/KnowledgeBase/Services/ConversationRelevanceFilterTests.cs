using Anela.Heblo.Application.Features.KnowledgeBase;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase.Services;

public class ConversationRelevanceFilterTests
{
    private readonly Mock<IChatClient> _chatClient = new();

    private ConversationRelevanceFilter Create()
        => new(_chatClient.Object, Options.Create(new KnowledgeBaseOptions()));

    private void SetupAnswer(string answer, Action<ChatOptions?>? capture = null, Action<IEnumerable<ChatMessage>>? captureMessages = null)
    {
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>((m, o, _) =>
            {
                capture?.Invoke(o);
                captureMessages?.Invoke(m);
            })
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, answer)]));
    }

    [Fact]
    public async Task IsAdviceAsync_AnswerNe_ReturnsFalse()
    {
        SetupAnswer("NE");

        Assert.False(await Create().IsAdviceAsync("přepis"));
    }

    [Fact]
    public async Task IsAdviceAsync_AnswerAno_ReturnsTrue()
    {
        SetupAnswer("ANO.");

        Assert.True(await Create().IsAdviceAsync("přepis"));
    }

    [Fact]
    public async Task IsAdviceAsync_UnexpectedAnswer_ReturnsTrue()
    {
        SetupAnswer("Možná");

        Assert.True(await Create().IsAdviceAsync("přepis"));
    }

    [Fact]
    public async Task IsAdviceAsync_UsesConfiguredModel()
    {
        ChatOptions? captured = null;
        SetupAnswer("ANO", o => captured = o);

        await Create().IsAdviceAsync("přepis");

        Assert.Equal("claude-haiku-5-5", captured?.ModelId);
    }

    [Fact]
    public async Task IsAdviceAsync_ClientThrows_Propagates()
    {
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("boom"));

        await Assert.ThrowsAsync<HttpRequestException>(() => Create().IsAdviceAsync("přepis"));
    }

    [Theory]
    [InlineData("**NE**")]
    [InlineData("„NE“")]
    public async Task IsAdviceAsync_DecoratedNe_ReturnsFalse(string answer)
    {
        SetupAnswer(answer);

        Assert.False(await Create().IsAdviceAsync("přepis"));
    }

    [Theory]
    [InlineData("Nevím")]
    [InlineData("Nelze určit")]
    [InlineData("Nejisté")]
    public async Task IsAdviceAsync_WordStartingWithNe_ReturnsTrue(string answer)
    {
        SetupAnswer(answer);

        Assert.True(await Create().IsAdviceAsync("přepis"));
    }

    [Fact]
    public async Task IsAdviceAsync_SendsPromptNewlineTranscript()
    {
        List<ChatMessage>? sent = null;
        SetupAnswer("ANO", captureMessages: m => sent = m.ToList());

        await Create().IsAdviceAsync("přepis");

        Assert.Equal(new SmartsuppLearningOptions().RelevancePrompt + "\npřepis", Assert.Single(sent!).Text);
    }

    [Fact]
    public async Task IsAdviceAsync_TruncatesLongTranscript()
    {
        List<ChatMessage>? sent = null;
        SetupAnswer("ANO", captureMessages: m => sent = m.ToList());
        var prompt = new SmartsuppLearningOptions().RelevancePrompt;

        await Create().IsAdviceAsync(new string('x', 50_000));

        Assert.Equal(prompt.Length + 1 + 20_000, Assert.Single(sent!).Text.Length);
    }

    [Fact]
    public async Task IsAdviceAsync_LimitsMaxOutputTokens()
    {
        ChatOptions? captured = null;
        SetupAnswer("ANO", o => captured = o);

        await Create().IsAdviceAsync("přepis");

        Assert.Equal(5, captured?.MaxOutputTokens);
    }
}
