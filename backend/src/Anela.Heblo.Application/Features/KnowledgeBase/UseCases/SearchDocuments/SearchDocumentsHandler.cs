using System.ClientModel;
using Anela.Heblo.Application.Features.KnowledgeBase.Services;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Application.Shared.Rag;
using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Domain.Features.Rag;
using MediatR;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.KnowledgeBase.UseCases.SearchDocuments;

public class SearchDocumentsHandler : IRequestHandler<SearchDocumentsRequest, SearchDocumentsResponse>
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly IKnowledgeBaseRepository _repository;
    private readonly KnowledgeBaseOptions _options;
    private readonly IRagQueryExpander _expander;
    private readonly IQuestionTagLibrary _tagLibrary;
    private readonly IRagInteractionRecorder _recorder;
    private readonly ILogger<SearchDocumentsHandler> _logger;

    public SearchDocumentsHandler(
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IKnowledgeBaseRepository repository,
        IOptions<KnowledgeBaseOptions> options,
        IRagQueryExpander expander,
        IQuestionTagLibrary tagLibrary,
        IRagInteractionRecorder recorder,
        ILogger<SearchDocumentsHandler> logger)
    {
        _embeddingGenerator = embeddingGenerator;
        _repository = repository;
        _options = options.Value;
        _expander = expander;
        _tagLibrary = tagLibrary;
        _recorder = recorder;
        _logger = logger;
    }

    public async Task<SearchDocumentsResponse> Handle(
        SearchDocumentsRequest request,
        CancellationToken cancellationToken)
    {
        var expansionConfig = await _tagLibrary.BuildExpansionConfigAsync(_options.ToExpansionConfig(), cancellationToken);
        var expansion = await _expander.ExpandAsync(request.Query, expansionConfig, cancellationToken);
        var queryToEmbed = expansion.QueryToEmbed;

        // Recorded before embedding so the tags survive a transient embedding/vector-DB failure.
        _recorder.RecordQuestionTags(expansion.ProblemTags, expansion.ProductTags);

        float[] queryEmbedding;
        try
        {
            var embeddings = await _embeddingGenerator.GenerateAsync(
                [queryToEmbed],
                _options.ToEmbeddingOptions(),
                cancellationToken);
            queryEmbedding = embeddings[0].Vector.ToArray();
        }
        catch (ClientResultException ex) when (ex.Status == 429 || ex.Status >= 500)
        {
            // OpenAI quota exhausted (insufficient_quota), rate limited or server error. Retrying cannot help.
            _logger.LogWarning(ex,
                "Embedding provider unavailable (HTTP {Status}) for KnowledgeBase search",
                ex.Status);
            return new SearchDocumentsResponse
            {
                Success = false,
                ErrorCode = ErrorCodes.KnowledgeBaseAiUnavailable
            };
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException or TaskCanceledException)
        {
            _logger.LogWarning(ex,
                "Transient embedding failure for query '{Query}' — exceptionType: {ExceptionType}, innerExceptionType: {InnerExceptionType}",
                request.Query,
                ex.GetType().Name,
                ex.InnerException?.GetType().Name ?? "none");
            return new SearchDocumentsResponse();
        }

        List<(KnowledgeBaseChunk Chunk, double Score)> results;
        try
        {
            results = await _repository.SearchSimilarAsync(queryEmbedding, request.TopK, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException or TaskCanceledException)
        {
            _logger.LogWarning(ex,
                "Transient vector DB failure during SearchSimilarAsync for query '{Query}' — exceptionType: {ExceptionType}, innerExceptionType: {InnerExceptionType}",
                request.Query,
                ex.GetType().Name,
                ex.InnerException?.GetType().Name ?? "none");
            return new SearchDocumentsResponse();
        }

        var above = results.Where(r => r.Score >= _options.MinSimilarityScore).ToList();
        var belowCount = results.Count - above.Count;

        // Capture the retrieval artifacts for the eval-dataset log. The recorder is scoped, so a feature
        // handler (Ask / Draft Reply) that invoked this search via the same MediatR scope can read them.
        _recorder.RecordRetrieval(
            queryToEmbed,
            request.TopK,
            above.Select(r => new RagRetrievedChunk
            {
                ChunkId = r.Chunk.Id,
                DocumentId = r.Chunk.DocumentId,
                Filename = r.Chunk.Document.Filename,
                SourcePath = r.Chunk.Document.SourcePath,
                Content = r.Chunk.Content,
                Score = r.Score,
            }).ToList());

        return new SearchDocumentsResponse
        {
            BelowThresholdCount = belowCount,
            Chunks = above.Select(r => new ChunkResult
            {
                ChunkId = r.Chunk.Id,
                DocumentId = r.Chunk.DocumentId,
                Content = r.Chunk.Content,
                Score = r.Score,
                SourceFilename = r.Chunk.Document.Filename,
                SourcePath = r.Chunk.Document.SourcePath
            }).ToList()
        };
    }
}
