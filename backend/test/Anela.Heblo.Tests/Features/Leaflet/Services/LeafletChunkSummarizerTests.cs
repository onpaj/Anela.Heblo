using Anela.Heblo.Application.Features.Leaflet;
using Anela.Heblo.Application.Features.Leaflet.Services;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.Leaflet.Services;

public class LeafletChunkSummarizerTests
{
    private readonly Mock<IChatClient> _chatClient = new();

    private LeafletChunkSummarizer Create(LeafletOptions? options = null)
        => new(_chatClient.Object, Options.Create(options ?? new LeafletOptions()));

    private void SetupChatResponse(ChatResponse response)
        => _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

    private void VerifyChatNeverCalled()
        => _chatClient.Verify(
            c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

    [Fact]
    public async Task SummarizeAsync_WhenDisabled_ReturnsChunkTextUnchangedWithoutCallingLlm()
    {
        const string chunkText = "Leták: Pleťový krém s kyselinou hyaluronovou";
        var summarizer = Create(new LeafletOptions { SummarizationEnabled = false });

        var result = await summarizer.SummarizeAsync(chunkText);

        result.Should().Be(chunkText);
        VerifyChatNeverCalled();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public async Task SummarizeAsync_EmptyOrWhitespaceChunkText_ReturnsInputUnchangedWithoutCallingLlm(string chunkText)
    {
        var summarizer = Create();

        var result = await summarizer.SummarizeAsync(chunkText);

        result.Should().Be(chunkText);
        VerifyChatNeverCalled();
    }

    [Fact]
    public async Task SummarizeAsync_WhenEnabled_ReturnsResponseText()
    {
        const string chunkText = "Leták: Pleťový krém s kyselinou hyaluronovou pro suchou pleť";
        const string expectedSummary = "Produkt: pleťový krém; Ingredience: kyselina hyaluronová";
        SetupChatResponse(new ChatResponse([new ChatMessage(ChatRole.Assistant, expectedSummary)]));
        var summarizer = Create();

        var result = await summarizer.SummarizeAsync(chunkText);

        result.Should().Be(expectedSummary);
    }

    [Fact]
    public async Task SummarizeAsync_WhenEnabled_SendsSinglePromptContainingConfiguredPromptAndChunkText()
    {
        const string chunkText = "Leták: Tělové mléko s bambuckým máslem";
        const string prompt = "Shrň následující leták:";
        IEnumerable<ChatMessage>? captured = null;
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>((m, _, _) => captured = m.ToList())
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "summary")]));
        var summarizer = Create(new LeafletOptions { SummarizationPrompt = prompt });

        await summarizer.SummarizeAsync(chunkText);

        captured.Should().NotBeNull();
        var message = captured!.Should().ContainSingle().Subject;
        message.Role.Should().Be(ChatRole.User);
        message.Text.Should().Be(prompt + "\n" + chunkText);
    }

    [Fact]
    public async Task SummarizeAsync_WhenResponseHasNoMessages_FallsBackToChunkText()
    {
        const string chunkText = "Leták: Šampon s kopřivou";
        SetupChatResponse(new ChatResponse(new List<ChatMessage>()));
        var summarizer = Create();

        var result = await summarizer.SummarizeAsync(chunkText);

        result.Should().Be(chunkText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SummarizeAsync_WhenResponseTextIsEmptyOrWhitespace_FallsBackToChunkText(string responseText)
    {
        const string chunkText = "Leták: Šampon s kopřivou";
        SetupChatResponse(new ChatResponse([new ChatMessage(ChatRole.Assistant, responseText)]));
        var summarizer = Create();

        var result = await summarizer.SummarizeAsync(chunkText);

        result.Should().Be(chunkText);
    }
}
