using System.Security.Cryptography;
using System.Text;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.IndexDocument;
using Anela.Heblo.Application.Features.Smartsupp.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Domain.Shared.Rag;
using Hangfire;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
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
    private const int MaxConsecutiveFailures = 5;

    private readonly ISmartsuppConversationExportSource _exportSource;
    private readonly IServiceScopeFactory _scopeFactory;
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
        IServiceScopeFactory scopeFactory,
        IRecurringJobStatusChecker statusChecker,
        IKnowledgeBaseRepository knowledgeBaseRepository,
        IOptions<KnowledgeBaseOptions> options,
        TimeProvider timeProvider,
        ILogger<KnowledgeBaseSmartsuppLearningJob> logger)
    {
        _exportSource = exportSource;
        _scopeFactory = scopeFactory;
        _statusChecker = statusChecker;
        _knowledgeBaseRepository = knowledgeBaseRepository;
        _options = options.Value.SmartsuppLearning;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!await _statusChecker.IsJobEnabledAsync(Metadata.JobName, cancellationToken))
        {
            _logger.LogInformation("Job {JobName} is disabled. Skipping.", Metadata.JobName);
            return;
        }

        if (_options.MaxConversationsPerRun <= 0 || _options.SettleDelayHours < 0)
        {
            _logger.LogError(
                "{JobName} has invalid options (MaxConversationsPerRun={Max}, SettleDelayHours={Delay}). Nothing processed.",
                Metadata.JobName, _options.MaxConversationsPerRun, _options.SettleDelayHours);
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

            if (counters.ConsecutiveFailures >= MaxConsecutiveFailures)
            {
                _logger.LogWarning(
                    "{JobName} stopping after {Failures} consecutive failures.", Metadata.JobName, counters.ConsecutiveFailures);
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
        if (settled.Count == 0)
        {
            // Warning, not Information: prod keeps only Warning+ and an empty source is never normal.
            _logger.LogWarning(
                "{JobName} found no settled conversations before {Cutoff}. Nothing to index.",
                Metadata.JobName, cutoff);
        }

        var documents = (await _knowledgeBaseRepository.GetDocumentRefsBySourcePathPrefixAsync(SourcePathPrefix, cancellationToken))
            .GroupBy(d => d.SourcePath)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.CreatedAt).First());

        return settled
            .OrderByDescending(c => c.LastMessageAt)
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

            // Fresh scope per conversation: a failed SaveChanges must not poison later saves.
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IKnowledgeBaseRepository>();

            if (transcript is null)
            {
                await RecordEmptyMarkerAsync(repository, conversation, existing, cancellationToken);
                counters.Empty++;
                counters.ConsecutiveFailures = 0;
                return;
            }

            if (existing is { Status: DocumentStatus.Failed or DocumentStatus.Processing })
            {
                await repository.DeleteDocumentAsync(existing.Id, cancellationToken);
            }

            var response = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new IndexDocumentRequest
            {
                Filename = FilenameFor(conversation),
                SourcePath = SourcePathFor(conversation.ConversationId),
                ContentType = "text/plain",
                Content = Encoding.UTF8.GetBytes(transcript),
                DocumentType = DocumentType.Conversation,
                ApplyRelevanceFilter = true
            }, cancellationToken);

            counters.Record(response);
            counters.ConsecutiveFailures = 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to index Smartsupp conversation {ConversationId}", conversation.ConversationId);
            counters.Failed++;
            counters.ConsecutiveFailures++;
        }
    }

    /// <summary>
    /// A chat with no transcript text gets a chunkless <c>skipped</c> document, so it stops being a
    /// candidate (and costing a conversation load) until it receives a newer message. Indexing that
    /// newer version replaces the marker through the normal SourcePath identity match.
    /// </summary>
    private async Task RecordEmptyMarkerAsync(
        IKnowledgeBaseRepository repository,
        SmartsuppSettledConversation conversation,
        KnowledgeBaseDocumentRef? existing,
        CancellationToken cancellationToken)
    {
        if (existing is not null)
        {
            await repository.DeleteDocumentAsync(existing.Id, cancellationToken);
        }

        var sourcePath = SourcePathFor(conversation.ConversationId);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await repository.AddDocumentAsync(new KnowledgeBaseDocument
        {
            Id = Guid.NewGuid(),
            Filename = FilenameFor(conversation),
            SourcePath = sourcePath,
            ContentType = "text/plain",
            // Unique per conversation, never equal to a real transcript hash.
            ContentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"empty-transcript:{sourcePath}"))),
            DocumentType = DocumentType.Conversation,
            Status = DocumentStatus.Skipped,
            CreatedAt = now,
            IndexedAt = now,
        }, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
    }

    private static string SourcePathFor(string conversationId) => $"{SourcePathPrefix}{conversationId}";

    private static string FilenameFor(SmartsuppSettledConversation conversation) =>
        $"Smartsupp {conversation.LastMessageAt:yyyy-MM-dd} {conversation.ConversationId}.txt";

    private sealed class Counters
    {
        public int Indexed { get; set; }
        public int Skipped { get; set; }
        public int Unchanged { get; set; }
        public int Empty { get; set; }
        public int Failed { get; set; }
        public int ConsecutiveFailures { get; set; }
        public bool CapReached { get; set; }

        /// <summary>
        /// Every outcome costs a conversation load, so all of them bound the run. Unchanged chats
        /// stay candidates on later runs, so they must count or they could grow without bound.
        /// </summary>
        public int Processed => Indexed + Skipped + Unchanged + Empty + Failed;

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
