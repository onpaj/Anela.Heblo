using System.ClientModel;
using System.ClientModel.Primitives;
using Anela.Heblo.Application.Features.KnowledgeBase;
using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.AskQuestion;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.SearchDocuments;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Application.Shared.Rag;
using MediatR;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase.UseCases;

public class AskQuestionHandlerTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<IChatClient> _chatClient = new();
    private readonly Mock<IProductEnrichmentCache> _enrichmentCache = new();
    private readonly RagInteractionRecorder _recorder = new();
    private readonly Mock<ILogger<AskQuestionHandler>> _logger = new();
    private readonly Mock<IRecommendationKnowledgeSource> _recommendations = new();

    public AskQuestionHandlerTests() => SetupRecommendations();

    private AskQuestionHandler CreateHandler(KnowledgeBaseOptions? options = null) =>
        new(_mediator.Object, _chatClient.Object, Options.Create(options ?? new KnowledgeBaseOptions()),
            _enrichmentCache.Object, _recorder, _recommendations.Object,
            new ProductFamilyMatcher(_enrichmentCache.Object),
            new RecommendationPromptFormatter(NullLogger<RecommendationPromptFormatter>.Instance),
            _logger.Object);

    private static RecommendationKnowledge Rec(int id = 7, string text = "Doporučte masáž nožek.") => new()
    {
        Id = id,
        ProductFamily = "MAS009",
        Text = text,
        Keywords = ["atopie"],
        MatchedOn = RecommendationMatchKind.Tag,
        MatchedValue = "atopie",
    };

    private void SetupRecommendations(params RecommendationKnowledge[] items) =>
        _recommendations
            .Setup(r => r.FindAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);

    private Func<string?> CapturePrompt()
    {
        string? prompt = null;
        _chatClient
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (msgs, _, _) => prompt = msgs.First(m => m.Role == ChatRole.System).Text)
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "odpověď modelu")]));
        return () => prompt;
    }

    private void SetupEmptyCache() =>
        _enrichmentCache
            .Setup(c => c.GetProductLookupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ProductEnrichmentEntry>());

    private void SetupSearchWithChunk() =>
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchDocumentsResponse
            {
                Chunks = [new ChunkResult { ChunkId = Guid.NewGuid(), DocumentId = Guid.NewGuid(), Content = "some content", Score = 0.9, SourceFilename = "doc.pdf", SourcePath = "/doc.pdf" }]
            });

    [Fact]
    public async Task Handle_ReturnsAnswerWithSources()
    {
        SetupEmptyCache();
        var searchResponse = new SearchDocumentsResponse
        {
            Chunks =
            [
                new ChunkResult
                {
                    ChunkId = Guid.NewGuid(),
                    DocumentId = Guid.NewGuid(),
                    Content = "Max phenoxyethanol 1.0% per EU regulation",
                    Score = 0.95,
                    SourceFilename = "EU_reg.pdf",
                    SourcePath = "/archived/EU_reg.pdf"
                }
            ]
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), default))
            .ReturnsAsync(searchResponse);

        var chatResponse = new ChatResponse([new ChatMessage(ChatRole.Assistant, "The maximum allowed concentration is 1.0%.")]);
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                default))
            .ReturnsAsync(chatResponse);

        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Max phenoxyethanol?", TopK = 5 },
            default);

        Assert.Equal("The maximum allowed concentration is 1.0%.", result.Answer);
        Assert.Single(result.Sources);
        Assert.Equal("EU_reg.pdf", result.Sources[0].Filename);
    }

    [Fact]
    public async Task Handle_PassesConfiguredMaxOutputTokensToChatClient()
    {
        // Arrange
        SetupEmptyCache();
        SetupSearchWithChunk();
        ChatOptions? capturedOptions = null;
        _chatClient
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>((_, o, _) => capturedOptions = o)
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "odpověď")]));

        // Act
        await CreateHandler(new KnowledgeBaseOptions { ChatMaxTokens = 4096 }).Handle(
            new AskQuestionRequest { Question = "Co doporučuješ?", TopK = 5 }, default);

        // Assert
        Assert.NotNull(capturedOptions);
        Assert.Equal(4096, capturedOptions!.MaxOutputTokens);
    }

    [Fact]
    public async Task Handle_AnswerTruncatedByTokenLimit_LogsWarning()
    {
        // Arrange
        SetupEmptyCache();
        SetupSearchWithChunk();
        _chatClient
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "useknutá odpov")]) { FinishReason = ChatFinishReason.Length });

        // Act
        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Co doporučuješ?", TopK = 5 }, default);

        // Assert
        Assert.Equal("useknutá odpov", result.Answer);
        _logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("truncated")),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task Handle_EmptyChunks_ReturnsFallbackAnswerWithNoSources()
    {
        SetupEmptyCache();
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), default))
            .ReturnsAsync(new SearchDocumentsResponse { Chunks = [], BelowThresholdCount = 3 });

        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Co mi poradis na akne?", TopK = 5 },
            default);

        Assert.Equal("V dostupných dokumentech jsem nenašla relevantní informaci k vaší otázce.", result.Answer);
        Assert.Empty(result.Sources);
        _chatClient.Verify(c => c.GetResponseAsync(
            It.IsAny<IEnumerable<ChatMessage>>(),
            It.IsAny<ChatOptions?>(),
            default), Times.Never);
    }

    [Fact]
    public async Task Handle_WithProducts_InjectsProductTableIntoSystemPrompt()
    {
        var products = new Dictionary<string, ProductEnrichmentEntry>
        {
            ["AKL001"] = new() { ProductCode = "AKL001", ProductName = "Sérum ABC" },
            ["KRM002"] = new() { ProductCode = "KRM002", ProductName = "Hydratační krém" }
        };
        _enrichmentCache
            .Setup(c => c.GetProductLookupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(products);

        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), default))
            .ReturnsAsync(new SearchDocumentsResponse
            {
                Chunks = [new ChunkResult { ChunkId = Guid.NewGuid(), DocumentId = Guid.NewGuid(), Content = "some content", Score = 0.9, SourceFilename = "doc.pdf", SourcePath = "/doc.pdf" }]
            });

        IEnumerable<ChatMessage>? capturedMessages = null;
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                default))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (msgs, _, _) => capturedMessages = msgs)
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "odpověď")]));

        var options = new KnowledgeBaseOptions
        {
            AskQuestionSystemPrompt = "Kontext: {context}\nProdukty: {products}\nDotaz: {query}"
        };

        await CreateHandler(options).Handle(
            new AskQuestionRequest { Question = "Co doporučuješ?", TopK = 5 },
            default);

        var systemMessage = capturedMessages!.First(m => m.Role == ChatRole.System).Text!;
        Assert.Contains("AKL001 | Sérum ABC", systemMessage);
        Assert.Contains("KRM002 | Hydratační krém", systemMessage);
    }

    [Fact]
    public async Task Handle_EmptyProductCatalog_ProductsPlaceholderReplacedWithEmptyString()
    {
        SetupEmptyCache();
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), default))
            .ReturnsAsync(new SearchDocumentsResponse
            {
                Chunks = [new ChunkResult { ChunkId = Guid.NewGuid(), DocumentId = Guid.NewGuid(), Content = "some content", Score = 0.9, SourceFilename = "doc.pdf", SourcePath = "/doc.pdf" }]
            });

        IEnumerable<ChatMessage>? capturedMessages = null;
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                default))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (msgs, _, _) => capturedMessages = msgs)
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "odpověď")]));

        var options = new KnowledgeBaseOptions
        {
            AskQuestionSystemPrompt = "Kontext: {context}\nProdukty: {products}\nDotaz: {query}"
        };

        await CreateHandler(options).Handle(
            new AskQuestionRequest { Question = "Dotaz?", TopK = 5 },
            default);

        var systemMessage = capturedMessages!.First(m => m.Role == ChatRole.System).Text!;
        Assert.DoesNotContain("{products}", systemMessage);
        Assert.DoesNotContain("AKL001", systemMessage);
        Assert.Contains("Kontext:", systemMessage);
        Assert.Contains("Dotaz:", systemMessage);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(ObjectDisposedException))]
    public async Task Handle_ChatClientThrowsTransientException_ReturnsAiUnavailableError(Type exceptionType)
    {
        SetupEmptyCache();
        SetupSearchWithChunk();

        var exception = (Exception)Activator.CreateInstance(exceptionType, "simulated failure")!;
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Dotaz?", TopK = 5 },
            default);

        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.KnowledgeBaseAiUnavailable, result.ErrorCode);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task Handle_ChatClientThrowsClientResultException_ReturnsAiUnavailableError(int status)
    {
        SetupEmptyCache();
        SetupSearchWithChunk();

        var pipelineResponse = new Mock<PipelineResponse>();
        pipelineResponse.SetupGet(r => r.Status).Returns(status);
        _chatClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClientResultException(pipelineResponse.Object));

        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Dotaz?", TopK = 5 },
            default);

        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.KnowledgeBaseAiUnavailable, result.ErrorCode);
    }

    [Fact]
    public async Task Handle_SearchFailsWithAiUnavailable_PropagatesErrorWithoutCallingChat()
    {
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchDocumentsResponse { Success = false, ErrorCode = ErrorCodes.KnowledgeBaseAiUnavailable });

        var result = await CreateHandler().Handle(
            new AskQuestionRequest { Question = "Dotaz?", TopK = 5 },
            default);

        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.KnowledgeBaseAiUnavailable, result.ErrorCode);
        _chatClient.Verify(
            c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_RecordsRecommendedCodesFromResponse()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        _chatClient
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "Zkuste Klidné nožky.")])
            {
                AdditionalProperties = new AdditionalPropertiesDictionary
                {
                    [PostAnswerEnrichmentMiddleware.RecommendedProductCodesKey] = new[] { "MAS009" },
                },
            });

        await CreateHandler().Handle(new AskQuestionRequest { Question = "otoky", TopK = 5 }, default);

        Assert.Equal(["MAS009"], _recorder.RecommendedProductCodes);
    }

    [Fact]
    public async Task Handle_NoRecommendedKey_RecordsEmptyList()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        _chatClient
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse([new ChatMessage(ChatRole.Assistant, "Pijte vodu.")]));

        _recorder.RecordRecommendedProducts(["STALE"]);

        await CreateHandler().Handle(new AskQuestionRequest { Question = "otoky", TopK = 5 }, default);

        Assert.Empty(_recorder.RecommendedProductCodes);
    }

    [Fact]
    public async Task Ask_InjectsMatchedRecommendationsIntoPrompt()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        SetupRecommendations(Rec(text: "Doporučte masáž nožek."));
        var prompt = CapturePrompt();

        await CreateHandler().Handle(new AskQuestionRequest { Question = "atopie", TopK = 5 }, default);

        Assert.Contains("Doporučte masáž nožek.", prompt());
        Assert.DoesNotContain("{recommendations}", prompt());
    }

    [Fact]
    public async Task Ask_RecommendationTextWithPlaceholders_IsNotExpanded()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        SetupRecommendations(Rec(text: "Zeptejte se: {query} a {products}"));
        var prompt = CapturePrompt();

        await CreateHandler().Handle(new AskQuestionRequest { Question = "SECRETQ", TopK = 5 }, default);

        Assert.Contains("Zeptejte se: {query} a {products}", prompt());
    }

    [Fact]
    public async Task Ask_PassesProblemTagsAndMatchedFamiliesToSource()
    {
        _enrichmentCache
            .Setup(c => c.GetProductLookupAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, ProductEnrichmentEntry>
            {
                ["MAS009001"] = new() { ProductCode = "MAS009001", ProductName = "Klidné nožky" },
            });
        SetupSearchWithChunk();
        SetupRecommendations();
        CapturePrompt();
        _recorder.RecordQuestionTags(["atopie"], ["klidné nožky"]);

        await CreateHandler().Handle(new AskQuestionRequest { Question = "q", TopK = 5 }, default);

        _recommendations.Verify(r => r.FindAsync(
            It.Is<IReadOnlyCollection<string>>(t => t.SequenceEqual(new[] { "atopie" })),
            It.Is<IReadOnlyCollection<string>>(f => f.SequenceEqual(new[] { "MAS009" })),
            10,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Ask_NoChunksButRecommendations_CallsModel()
    {
        SetupEmptyCache();
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchDocumentsResponse { Chunks = [] });
        SetupRecommendations(Rec());
        CapturePrompt();

        var result = await CreateHandler().Handle(new AskQuestionRequest { Question = "atopie", TopK = 5 }, default);

        Assert.Equal("odpověď modelu", result.Answer);
        Assert.Empty(result.Sources);
        Assert.Single(result.Recommendations);
    }

    [Fact]
    public async Task Ask_NoChunksNoRecommendations_ReturnsFixedAnswer()
    {
        SetupEmptyCache();
        _mediator
            .Setup(m => m.Send(It.IsAny<SearchDocumentsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchDocumentsResponse { Chunks = [] });
        SetupRecommendations();

        var result = await CreateHandler().Handle(new AskQuestionRequest { Question = "q", TopK = 5 }, default);

        Assert.Equal("V dostupných dokumentech jsem nenašla relevantní informaci k vaší otázce.", result.Answer);
        Assert.Empty(result.Recommendations);
        _chatClient.Verify(c => c.GetResponseAsync(
            It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Ask_RecommendationSourceThrows_AnswersWithoutThem()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        _recommendations
            .Setup(r => r.FindAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        var prompt = CapturePrompt();

        var result = await CreateHandler().Handle(new AskQuestionRequest { Question = "q", TopK = 5 }, default);

        Assert.True(result.Success);
        Assert.Empty(result.Recommendations);
        Assert.Contains("(žádná)", prompt());
        _logger.Verify(l => l.Log(
            LogLevel.Error,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<InvalidOperationException>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task Ask_RecordsUsedRecommendationIds()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        SetupRecommendations(Rec(id: 7), Rec(id: 9));
        CapturePrompt();

        await CreateHandler().Handle(new AskQuestionRequest { Question = "q", TopK = 5 }, default);

        Assert.Equal([7, 9], _recorder.RecommendationIds);
    }

    [Fact]
    public async Task Ask_ResponseListsRecommendationsWithMatch()
    {
        SetupEmptyCache();
        SetupSearchWithChunk();
        SetupRecommendations(Rec(id: 7, text: new string('x', 500)));
        CapturePrompt();

        var result = await CreateHandler().Handle(new AskQuestionRequest { Question = "q", TopK = 5 }, default);

        var used = Assert.Single(result.Recommendations);
        Assert.Equal(7, used.Id);
        Assert.Equal("MAS009", used.ProductFamily);
        Assert.Equal(RecommendationMatchKind.Tag, used.MatchedOn);
        Assert.Equal("atopie", used.MatchedValue);
        Assert.Equal(200, used.Excerpt.Length);
    }
}
