using System.Text;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.IndexDocument;
using Anela.Heblo.Application.Features.Smartsupp.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Domain.Shared.Rag;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.KnowledgeBase.Infrastructure.Jobs;

/// <summary>
/// Weekly: feeds settled Smartsupp chats into the knowledge base. The relevance filter
/// (applied inside indexing) drops chats without skincare/product advice.
/// </summary>
public class KnowledgeBaseSmartsuppLearningJob : IRecurringJob
{
    private const string SourcePathPrefix = "smartsupp/";

    private readonly ISmartsuppConversationExportSource _exportSource;
    private readonly IMediator _mediator;
    private readonly IRecurringJobStatusChecker _statusChecker;
    private readonly IKnowledgeBaseRepository _knowledgeBaseRepository;
    private readonly SmartsuppLearningOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<KnowledgeBaseSmartsuppLearningJob> _logger;

    public RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "knowledge-base-smartsupp-learning",
        Category = RecurringJobCategory.Content,
        DisplayName = "Knowledge Base Smartsupp Learning",
        Description = "Weekly: indexes settled Smartsupp chats that contain product or skincare advice into the knowledge base",
        CronExpression = "0 2 * * 0",
        DefaultIsEnabled = true
    };

    public KnowledgeBaseSmartsuppLearningJob(
        ISmartsuppConversationExportSource exportSource,
        IMediator mediator,
        IRecurringJobStatusChecker statusChecker,
        IKnowledgeBaseRepository knowledgeBaseRepository,
        IOptions<KnowledgeBaseOptions> options,
        TimeProvider timeProvider,
        ILogger<KnowledgeBaseSmartsuppLearningJob> logger)
    {
        _exportSource = exportSource;
        _mediator = mediator;
        _statusChecker = statusChecker;
        _knowledgeBaseRepository = knowledgeBaseRepository;
        _options = options.Value.SmartsuppLearning;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!await _statusChecker.IsJobEnabledAsync(Metadata.JobName, cancellationToken))
        {
            _logger.LogInformation("Job {JobName} is disabled. Skipping.", Metadata.JobName);
            return;
        }

        var candidates = await SelectCandidatesAsync(cancellationToken);
        var counters = new Counters();

        foreach (var (conversation, existing) in candidates)
        {
            if (counters.Processed >= _options.MaxConversationsPerRun)
            {
                counters.CapReached = true;
                break;
            }

            await ProcessConversationAsync(conversation, existing, counters, cancellationToken);
        }

        _logger.LogInformation(
            "{JobName} complete. Candidates: {Candidates}, Indexed: {Indexed}, Skipped: {Skipped}, Unchanged: {Unchanged}, Empty: {Empty}, Failed: {Failed}, CapReached: {CapReached}",
            Metadata.JobName, candidates.Count, counters.Indexed, counters.Skipped, counters.Unchanged, counters.Empty, counters.Failed, counters.CapReached);
    }

    private async Task<List<(SmartsuppSettledConversation Conversation, KnowledgeBaseDocumentRef? Existing)>> SelectCandidatesAsync(
        CancellationToken cancellationToken)
    {
        var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-_options.SettleDelayHours);
        var settled = await _exportSource.ListSettledConversationsAsync(cutoff, cancellationToken);
        var documents = (await _knowledgeBaseRepository.GetDocumentRefsBySourcePathPrefixAsync(SourcePathPrefix, cancellationToken))
            .ToDictionary(d => d.SourcePath);

        return settled
            .Select(c => (Conversation: c, Existing: documents.GetValueOrDefault(SourcePathFor(c.ConversationId))))
            .Where(x => NeedsIndexing(x.Conversation, x.Existing))
            .ToList();
    }

    private static bool NeedsIndexing(SmartsuppSettledConversation conversation, KnowledgeBaseDocumentRef? existing) =>
        existing is null
        || existing.Status is DocumentStatus.Failed or DocumentStatus.Processing
        || existing.CreatedAt < conversation.LastMessageAt;

    private async Task ProcessConversationAsync(
        SmartsuppSettledConversation conversation,
        KnowledgeBaseDocumentRef? existing,
        Counters counters,
        CancellationToken cancellationToken)
    {
        try
        {
            var transcript = await _exportSource.BuildTranscriptAsync(conversation.ConversationId, cancellationToken);
            if (transcript is null)
            {
                counters.Empty++;
                return;
            }

            if (existing is { Status: DocumentStatus.Failed or DocumentStatus.Processing })
            {
                await _knowledgeBaseRepository.DeleteDocumentAsync(existing.Id, cancellationToken);
            }

            var response = await _mediator.Send(new IndexDocumentRequest
            {
                Filename = $"Smartsupp {conversation.LastMessageAt:yyyy-MM-dd} {conversation.ConversationId}.txt",
                SourcePath = SourcePathFor(conversation.ConversationId),
                ContentType = "text/plain",
                Content = Encoding.UTF8.GetBytes(transcript),
                DocumentType = DocumentType.Conversation,
                ApplyRelevanceFilter = true
            }, cancellationToken);

            counters.Record(response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to index Smartsupp conversation {ConversationId}", conversation.ConversationId);
            counters.Failed++;
        }
    }

    private static string SourcePathFor(string conversationId) => $"{SourcePathPrefix}{conversationId}";

    private sealed class Counters
    {
        public int Indexed { get; set; }
        public int Skipped { get; set; }
        public int Unchanged { get; set; }
        public int Empty { get; set; }
        public int Failed { get; set; }
        public bool CapReached { get; set; }

        public int Processed => Indexed + Skipped;

        public void Record(IndexDocumentResponse response)
        {
            if (response.WasDuplicate)
            {
                Unchanged++;
            }
            else if (response.Status == DocumentStatus.Skipped)
            {
                Skipped++;
            }
            else
            {
                Indexed++;
            }
        }
    }
}
