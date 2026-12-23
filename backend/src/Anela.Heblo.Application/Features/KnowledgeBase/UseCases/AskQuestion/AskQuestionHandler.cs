using System.ClientModel;
using Anela.Heblo.Application.Features.KnowledgeBase.Contracts;
using Anela.Heblo.Application.Features.KnowledgeBase.Pipeline;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.SearchDocuments;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Application.Shared.Rag;
using Anela.Heblo.Domain.Features.Rag;
using MediatR;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.KnowledgeBase.UseCases.AskQuestion;

public class AskQuestionHandler : IRequestHandler<AskQuestionRequest, AskQuestionResponse>
{
    private readonly IMediator _mediator;
    private readonly IChatClient _chatClient;
    private readonly KnowledgeBaseOptions _options;
    private readonly IProductEnrichmentCache _enrichmentCache;
    private readonly IRagInteractionRecorder _recorder;
    private readonly IRecommendationKnowledgeSource _recommendationSource;
    private readonly ProductFamilyMatcher _familyMatcher;
    private readonly RecommendationPromptFormatter _recommendationFormatter;
    private readonly ILogger<AskQuestionHandler> _logger;

    private const int ExcerptLength = 200;

    public AskQuestionHandler(
        IMediator mediator,
        [FromKeyedServices(KnowledgeBaseConstants.EnrichedChatClientKey)] IChatClient chatClient,
        IOptions<KnowledgeBaseOptions> options,
        IProductEnrichmentCache enrichmentCache,
        IRagInteractionRecorder recorder,
        IRecommendationKnowledgeSource recommendationSource,
        ProductFamilyMatcher familyMatcher,
        RecommendationPromptFormatter recommendationFormatter,
        ILogger<AskQuestionHandler> logger)
    {
        _mediator = mediator;
        _chatClient = chatClient;
        _options = options.Value;
        _enrichmentCache = enrichmentCache;
        _recorder = recorder;
        _recommendationSource = recommendationSource;
        _familyMatcher = familyMatcher;
        _recommendationFormatter = recommendationFormatter;
        _logger = logger;
    }

    public async Task<AskQuestionResponse> Handle(
        AskQuestionRequest request,
        CancellationToken cancellationToken)
    {
        var searchResult = await _mediator.Send(
            new SearchDocumentsRequest { Query = request.Question, TopK = request.TopK },
            cancellationToken);

        if (!searchResult.Success)
        {
            return new AskQuestionResponse
            {
                Success = false,
                ErrorCode = searchResult.ErrorCode,
                Params = searchResult.Params
            };
        }

        var recommendations = await FindRecommendationsAsync(cancellationToken);

        if (!searchResult.Chunks.Any() && recommendations.Count == 0)
        {
            const string noResultAnswer = "V dostupných dokumentech jsem nenašla relevantní informaci k vaší otázce.";
            _recorder.RecordInteraction(RagFeature.KnowledgeBase, request.Question, systemPrompt: string.Empty, answer: noResultAnswer);
            return new AskQuestionResponse
            {
                Answer = noResultAnswer,
                Sources = [],
                Recommendations = []
            };
        }

        var context = string.Join(
            "\n\n---\n\n",
            searchResult.Chunks.Select(c => ContextSanitizer.StripMarkdownLinks(c.Content)));

        var productLookup = await _enrichmentCache.GetProductLookupAsync(cancellationToken);
        var productTable = string.Join("\n", productLookup.Values.OrderBy(p => p.ProductCode).Select(p => $"{p.ProductCode} | {p.ProductName}"));

        var recommendationSection = _recommendationFormatter.Format(recommendations, productLookup);
        // Recommendations are substituted last so tokens inside their text are not expanded.
        var promptWithContext = _options.AskQuestionSystemPrompt
            .Replace("{context}", context)
            .Replace("{products}", productTable)
            .Replace("{query}", request.Question);
        var systemPrompt = _recommendationFormatter.Apply(
            promptWithContext, recommendationSection, recommendations.Count > 0);

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, request.Question)
        };

        ChatResponse response;
        try
        {
            var chatOptions = new ChatOptions { MaxOutputTokens = _options.ChatMaxTokens };
            response = await _chatClient.GetResponseAsync(messages, chatOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or TaskCanceledException or ObjectDisposedException
            || ex is ClientResultException { Status: 429 or >= 500 })
        {
            _logger.LogWarning(ex, "AI service unavailable while processing KnowledgeBase/Ask");
            return new AskQuestionResponse
            {
                Success = false,
                ErrorCode = ErrorCodes.KnowledgeBaseAiUnavailable
            };
        }

        var answer = response.Text ?? string.Empty;

        if (response.FinishReason == ChatFinishReason.Length)
        {
            _logger.LogWarning(
                "KnowledgeBase/Ask answer truncated at the {MaxOutputTokens}-token limit ({AnswerLength} chars); raise KnowledgeBase:ChatMaxTokens",
                _options.ChatMaxTokens, answer.Length);
        }

        _recorder.RecordInteraction(RagFeature.KnowledgeBase, request.Question, systemPrompt, answer);
        _recorder.RecordRecommendedProducts(ReadRecommendedCodes(response));
        _recorder.RecordRecommendations(recommendations.Select(r => r.Id).ToList());

        return new AskQuestionResponse
        {
            Answer = answer,
            Sources = searchResult.Chunks.Select(c => new SourceReference
            {
                ChunkId = c.ChunkId,
                DocumentId = c.DocumentId,
                Filename = c.SourceFilename,
                Excerpt = c.Content[..Math.Min(ExcerptLength, c.Content.Length)],
                Score = c.Score
            }).ToList(),
            Recommendations = recommendations.Select(r => new UsedRecommendation
            {
                Id = r.Id,
                ProductFamily = r.ProductFamily,
                Excerpt = r.Text[..Math.Min(ExcerptLength, r.Text.Length)],
                MatchedOn = r.MatchedOn,
                MatchedValue = r.MatchedValue
            }).ToList()
        };
    }

    private async Task<IReadOnlyList<RecommendationKnowledge>> FindRecommendationsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var families = await _familyMatcher.MatchFamiliesAsync(_recorder.ProductTags, cancellationToken);
            return await _recommendationSource.FindAsync(
                _recorder.ProblemTags, families, KnowledgeBaseConstants.MaxRecommendationsPerAnswer, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Recommendation lookup failed for KnowledgeBase/Ask; answering without recommendations");
            return [];
        }
    }

    private static IReadOnlyList<string> ReadRecommendedCodes(ChatResponse response) =>
        response.AdditionalProperties?.TryGetValue(PostAnswerEnrichmentMiddleware.RecommendedProductCodesKey, out var value) == true
        && value is IReadOnlyList<string> codes
            ? codes
            : [];
}
