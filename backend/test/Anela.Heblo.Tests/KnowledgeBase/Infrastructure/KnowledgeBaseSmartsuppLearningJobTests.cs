using System.Text;
using Anela.Heblo.Application.Features.KnowledgeBase;
using Anela.Heblo.Application.Features.KnowledgeBase.Infrastructure.Jobs;
using Anela.Heblo.Application.Features.KnowledgeBase.UseCases.IndexDocument;
using Anela.Heblo.Application.Features.Smartsupp.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.KnowledgeBase;
using Anela.Heblo.Domain.Shared.Rag;
using MediatR;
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

    public KnowledgeBaseSmartsuppLearningJobTests()
    {
        _statusChecker.Setup(s => s.IsJobEnabledAsync("knowledge-base-smartsupp-learning", It.IsAny<CancellationToken>(), true)).ReturnsAsync(true);
        _repository.Setup(r => r.GetDocumentRefsBySourcePathPrefixAsync("smartsupp/", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<KnowledgeBaseDocumentRef>());
        _mediator.Setup(m => m.Send(It.IsAny<IndexDocumentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((r, _) => _sent.Add((IndexDocumentRequest)r))
            .ReturnsAsync(new IndexDocumentResponse { Status = DocumentStatus.Indexed, WasDuplicate = false });
    }

    private KnowledgeBaseSmartsuppLearningJob CreateJob(int cap = 300) => new(
        _source.Object, _mediator.Object, _statusChecker.Object, _repository.Object,
        Options.Create(new KnowledgeBaseOptions { SmartsuppLearning = new SmartsuppLearningOptions { MaxConversationsPerRun = cap } }),
        _time, NullLogger<KnowledgeBaseSmartsuppLearningJob>.Instance);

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
    public async Task ExecuteAsync_NullTranscript_SendsNothing()
    {
        Settled(("c-1", LastMessage));
        _source.Setup(s => s.BuildTranscriptAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        await CreateJob().ExecuteAsync();

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ExecuteAsync_StopsAtCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));

        await CreateJob(cap: 2).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-1", "smartsupp/c-2" }, _sent.Select(r => r.SourcePath));
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateResults_DoNotCountTowardCap()
    {
        Settled(("c-1", LastMessage), ("c-2", LastMessage.AddHours(1)), ("c-3", LastMessage.AddHours(2)));
        _mediator.Setup(m => m.Send(It.Is<IndexDocumentRequest>(r => r.SourcePath == "smartsupp/c-1"), It.IsAny<CancellationToken>()))
            .Callback<IRequest<IndexDocumentResponse>, CancellationToken>((r, _) => _sent.Add((IndexDocumentRequest)r))
            .ReturnsAsync(new IndexDocumentResponse { Status = DocumentStatus.Indexed, WasDuplicate = true });

        await CreateJob(cap: 1).ExecuteAsync();

        Assert.Equal(new[] { "smartsupp/c-1", "smartsupp/c-2" }, _sent.Select(r => r.SourcePath));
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
