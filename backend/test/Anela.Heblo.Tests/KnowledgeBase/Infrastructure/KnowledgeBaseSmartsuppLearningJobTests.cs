using System.Text;
using Anela.Heblo.Application.Features.KnowledgeBase;
using Anela.Heblo.Application.Features.KnowledgeBase.Infrastructure.Jobs;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.IndexDocument;
using Anela.Heblo.Application.Features.Smartsupp.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Domain.Shared.Rag;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.KnowledgeBase.Infrastructure;

public class KnowledgeBaseSmartsuppLearningJobTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LastMessage = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private readonly Mock<ISmartsuppConversationExportSource> _source = new();
    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<IRecurringJobStatusChecker> _statusChecker = new();
    private readonly Mock<IKnowledgeBaseRepository> _repository = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));
    private readonly List<IndexDocumentRequest> _sent = new();
    private readonly List<string> _calls = new();
    private readonly Mock<IServiceScopeFactory> _scopeFactory = new();

    public KnowledgeBaseSmartsuppLearningJobTests()
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(IMediator))).Returns(_mediator.Object);
        provider.Setup(p => p.GetService(typeof(IKnowledgeBaseRepository))).Returns(_repository.Object);
        var scope = new Mock<IServiceScope>();
        scope.SetupGet(s => s.ServiceProvider).Returns(provider.Object);
        _scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);
        _statusChecker.Setup(s => s.IsJobEnabledAsync("knowledge-base-smartsupp-learning", It.IsAny<CancellationToken>(), true)).ReturnsAsync(true);
        _repository.Setup(r => r.GetDocumentRefsBySourcePathPrefixAsync("smartsupp/", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<KnowledgeBaseDocumentRef>());
        _mediator.Setup(m => m.Send(It.IsAny<IndexDocumentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((r, _) => _sent.Add((IndexDocumentRequest)r))
            .ReturnsAsync(new IndexDocumentResponse { Status = DocumentStatus.Indexed, WasDuplicate = false });
    }

    private KnowledgeBaseSmartsuppLearningJob CreateJob(
        int cap = 300, int settleHours = 24, ILogger<KnowledgeBaseSmartsuppLearningJob>? logger = null) => new(
        _source.Object, _scopeFactory.Object, _statusChecker.Object, _repository.Object,
        Options.Create(new KnowledgeBaseOptions { SmartsuppLearning = new SmartsuppLearningOptions { MaxConversationsPerRun = cap, SettleDelayHours = settleHours } }),
        _time, logger ?? NullLogger<KnowledgeBaseSmartsuppLearningJob>.Instance);

    private void Settled(params (string Id, DateTime At)[] conversations)
    {
        _source.Setup(s => s.ListSettledConversationsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(conversations.Select(c => new SmartsuppSettledConversation { ConversationId = c.Id, LastMessageAt = c.At }).ToList());
        _source.Setup(s => s.BuildTranscriptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, CancellationToken _) => $"transcript {id}");
    }

    private void ExistingDocs(params KnowledgeBaseDocumentRef[] docs) =>
        _repository.Setup(r => r.GetDocumentRefsBySourcePathPrefixAsync("smartsupp/", It.IsAny<CancellationToken>()))
            .ReturnsAsync(docs.ToList());

    [Fact]
    public async Task ExecuteAsync_Disabled_DoesNothing()
    {
        _statusChecker.Setup(s => s.IsJobEnabledAsync("knowledge-base-smartsupp-learning", It.IsAny<CancellationToken>(), true)).ReturnsAsync(false);

        await CreateJob().ExecuteAsync();

        _source.VerifyNoOtherCalls();
        _mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExecuteAsync_SendsNewSettledConversation_WithFilterFlagAndSmartsuppIdentity()
    {
        Settled(("c-1", LastMessage));

        await CreateJob().ExecuteAsync();

        var request = Assert.Single(_sent);
        Assert.Equal("smartsupp/c-1", request.SourcePath);
        Assert.Equal("Smartsupp 2026-11-02 c-1.txt", request.Filename);
        Assert.Equal("text/plain", request.ContentType);
        Assert.Equal(DocumentType.Conversation, request.DocumentType);
        Assert.True(request.ApplyRelevanceFilter);
        Assert.Equal("transcript c-1", Encoding.UTF8.GetString(request.Content));
    }

    [Fact]
    public async Task ExecuteAsync_UsesSettleDelayCutoff()
    {
        Settled();
        DateTime? cutoff = null;
        _source.Setup(s => s.ListSettledConversationsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback<DateTime, CancellationToken>((c, _) => cutoff = c)
            .ReturnsAsync(new List<SmartsuppSettledConversation>());

        await CreateJob().ExecuteAsync();

        Assert.NotNull(cutoff);
        Assert.InRange(cutoff!.Value, Now.AddHours(-24).AddMinutes(-1), Now.AddHours(-24).AddMinutes(1));
    }

    [Fact]
    public async Task ExecuteAsync_LogsWarning_WhenNoSettledConversationsFound()
    {
        // Arrange: prod logs keep only Warning+, so an empty source must be visible there.
        Settled();
        var logger = new Mock<ILogger<KnowledgeBaseSmartsuppLearningJob>>();

        // Act
        await CreateJob(logger: logger.Object).ExecuteAsync();

        // Assert
        logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("no settled conversations")),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotLogWarning_WhenSettledConversationsExist()
    {
        // Arrange
        Settled(("c-1", LastMessage));
        var logger = new Mock<ILogger<KnowledgeBaseSmartsuppLearningJob>>();

        // Act
        await CreateJob(logger: logger.Object).ExecuteAsync();

        // Assert
        logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsConversation_WhenIndexedDocIsNewerThanLastMessage()
    {
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(Guid.NewGuid(), "smartsupp/c-1", DocumentStatus.Indexed, LastMessage.AddDays(1)));

        await CreateJob().ExecuteAsync();

        Assert.Empty(_sent);
        _source.Verify(s => s.BuildTranscriptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ResendsConversation_WhenLastMessageAfterDocCreated()
    {
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(Guid.NewGuid(), "smartsupp/c-1", DocumentStatus.Skipped, LastMessage.AddDays(-1)));

        await CreateJob().ExecuteAsync();

        Assert.Single(_sent);
        _repository.Verify(r => r.DeleteDocumentAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(DocumentStatus.Failed)]
    [InlineData(DocumentStatus.Processing)]
    public async Task ExecuteAsync_DeletesStuckDocument_AndRetries(DocumentStatus status)
    {
        var id = Guid.NewGuid();
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(id, "smartsupp/c-1", status, LastMessage.AddDays(1)));

        await CreateJob().ExecuteAsync();

        _repository.Verify(r => r.DeleteDocumentAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(_sent);
    }

    [Fact]
    public async Task ExecuteAsync_NullTranscript_SendsNothing_AndRecordsSkippedMarker()
    {
        Settled(("c-1", LastMessage));
        _source.Setup(s => s.BuildTranscriptAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        KnowledgeBaseDocument? marker = null;
        _repository.Setup(r => r.AddDocumentAsync(It.IsAny<KnowledgeBaseDocument>(), It.IsAny<CancellationToken>()))
            .Callback<KnowledgeBaseDocument, CancellationToken>((d, _) => marker = d)
            .Returns(Task.CompletedTask);

        await CreateJob().ExecuteAsync();

        Assert.Empty(_sent);
        Assert.NotNull(marker);
        Assert.Equal("smartsupp/c-1", marker!.SourcePath);
        Assert.Equal(DocumentStatus.Skipped, marker.Status);
        Assert.Equal(DocumentType.Conversation, marker.DocumentType);
        Assert.Equal(Now, marker.CreatedAt);
        Assert.Equal(64, marker.ContentHash.Length);
        _repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyMarkerNewerThanLastMessage_IsNotLoadedAgain()
    {
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(Guid.NewGuid(), "smartsupp/c-1", DocumentStatus.Skipped, Now));

        await CreateJob().ExecuteAsync();

        _source.Verify(s => s.BuildTranscriptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_NullTranscript_ReplacesExistingDocumentWithMarker()
    {
        var id = Guid.NewGuid();
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(id, "smartsupp/c-1", DocumentStatus.Failed, LastMessage.AddDays(1)));
        _source.Setup(s => s.BuildTranscriptAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        await CreateJob().ExecuteAsync();

        _repository.Verify(r => r.DeleteDocumentAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.AddDocumentAsync(It.Is<KnowledgeBaseDocument>(d => d.SourcePath == "smartsupp/c-1"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyResults_CountTowardCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));
        _source.Setup(s => s.BuildTranscriptAsync("c-3", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        await CreateJob(cap: 2).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-2" }, _sent.Select(r => r.SourcePath));
        _source.Verify(s => s.BuildTranscriptAsync("c-1", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_StopsAtCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));

        await CreateJob(cap: 2).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-3", "smartsupp/c-2" }, _sent.Select(r => r.SourcePath));
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateResults_CountTowardCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));
        _mediator.Setup(m => m.Send(It.Is<IndexDocumentRequest>(r => r.SourcePath == "smartsupp/c-3"), It.IsAny<CancellationToken>()))
            .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((r, _) => _sent.Add((IndexDocumentRequest)r))
            .ReturnsAsync(new IndexDocumentResponse { Status = DocumentStatus.Indexed, WasDuplicate = true });

        await CreateJob(cap: 1).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-3" }, _sent.Select(r => r.SourcePath));
    }

    [Fact]
    public async Task ExecuteAsync_ContinuesAfterFailure()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)));
        _mediator.Setup(m => m.Send(It.Is<IndexDocumentRequest>(r => r.SourcePath == "smartsupp/c-1"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        await CreateJob().ExecuteAsync();

        Assert.Single(_sent);
        Assert.Equal("smartsupp/c-2", _sent[0].SourcePath);
    }

    private void FailFor(params string[] ids)
    {
        foreach (var id in ids)
        {
            _mediator.Setup(m => m.Send(It.Is<IndexDocumentRequest>(r => r.SourcePath == $"smartsupp/{id}"), It.IsAny<CancellationToken>()))
                .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((r, _) => _sent.Add((IndexDocumentRequest)r))
                .ThrowsAsync(new InvalidOperationException("boom"));
        }
    }

    private static (string, DateTime)[] Many(int count) =>
        Enumerable.Range(1, count).Select(i => ($"c-{i}", LastMessage.AddHours(i))).ToArray();

    [Fact]
    public async Task ExecuteAsync_FailuresCountTowardCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));
        FailFor("c-3");

        await CreateJob(cap: 2).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-3", "smartsupp/c-2" }, _sent.Select(r => r.SourcePath));
    }

    [Fact]
    public async Task ExecuteAsync_StopsAfterFiveConsecutiveFailures()
    {
        Settled(Many(7));
        FailFor("c-7", "c-6", "c-5", "c-4", "c-3", "c-2", "c-1");

        await CreateJob().ExecuteAsync();

        Assert.Equal(5, _sent.Count);
        Assert.DoesNotContain(_sent, r => r.SourcePath == "smartsupp/c-2");
    }

    [Fact]
    public async Task ExecuteAsync_SuccessResetsFailureStreak()
    {
        Settled(Many(9));
        FailFor("c-9", "c-8", "c-7", "c-6", "c-4", "c-3", "c-2", "c-1");

        await CreateJob().ExecuteAsync();

        Assert.Equal(9, _sent.Count);
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateSourcePathRows_DoNotThrow()
    {
        Settled(("c-1", LastMessage));
        ExistingDocs(
            new KnowledgeBaseDocumentRef(Guid.NewGuid(), "smartsupp/c-1", DocumentStatus.Indexed, LastMessage.AddDays(-2)),
            new KnowledgeBaseDocumentRef(Guid.NewGuid(), "smartsupp/c-1", DocumentStatus.Indexed, LastMessage.AddDays(1)));

        await CreateJob().ExecuteAsync();

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ExecuteAsync_InvalidOptions_ProcessesNothing()
    {
        Settled(("c-1", LastMessage));

        await CreateJob(cap: 0).ExecuteAsync();
        await CreateJob(settleHours: -1).ExecuteAsync();

        Assert.Empty(_sent);
        _source.Verify(s => s.ListSettledConversationsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_StuckDocument_IsDeletedBeforeSend()
    {
        var id = Guid.NewGuid();
        Settled(("c-1", LastMessage));
        ExistingDocs(new KnowledgeBaseDocumentRef(id, "smartsupp/c-1", DocumentStatus.Failed, LastMessage.AddDays(1)));
        _repository.Setup(r => r.DeleteDocumentAsync(id, It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("delete")).Returns(Task.CompletedTask);
        _mediator.Setup(m => m.Send(It.IsAny<IndexDocumentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((_, _) => _calls.Add("send"))
            .ReturnsAsync(new IndexDocumentResponse { Status = DocumentStatus.Indexed });

        await CreateJob().ExecuteAsync();

        Assert.Equal(new[] { "delete", "send" }, _calls);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationDuringTranscript_Rethrows()
    {
        Settled(("c-1", LastMessage));
        using var cts = new CancellationTokenSource();
        _source.Setup(s => s.BuildTranscriptAsync("c-1", It.IsAny<CancellationToken>()))
            .Callback(() => cts.Cancel())
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateJob().ExecuteAsync(cts.Token));
        Assert.Empty(_sent);
    }

    [Fact]
    public void Metadata_HasExpectedNameCronAndCategory()
    {
        var metadata = CreateJob().Metadata;

        Assert.Equal("knowledge-base-smartsupp-learning", metadata.JobName);
        Assert.Equal("0 2 * * 0", metadata.CronExpression);
        Assert.Equal(RecurringJobCategory.Content, metadata.Category);
        Assert.True(metadata.DefaultIsEnabled);
    }
}
