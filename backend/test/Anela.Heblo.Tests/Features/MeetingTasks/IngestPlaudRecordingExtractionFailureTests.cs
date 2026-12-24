using Anela.Heblo.Application.Features.MeetingTasks;
using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Application.Features.MeetingTasks.UseCases.IngestPlaudRecording;
using Anela.Heblo.Domain.Features.MeetingTasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Anela.Heblo.Tests.Features.MeetingTasks;

public sealed class IngestPlaudRecordingExtractionFailureTests
{
    private const string RecordingId = "f_abc";

    private readonly Mock<IMeetingTranscriptRepository> _repo = new();
    private readonly Mock<IPlaudClient> _plaud = new();
    private readonly Mock<IMeetingTaskExtractor> _extractor = new();
    private readonly Mock<IMeetingUserDirectory> _directory = new();
    private readonly Mock<ILogger<IngestPlaudRecordingHandler>> _logger = new();
    private MeetingTranscript? _stored;

    private IngestPlaudRecordingHandler CreateHandler(int maxAttempts = 1) => new(
        _repo.Object, _plaud.Object, _extractor.Object, _directory.Object,
        Options.Create(new MeetingTasksOptions { MaxExtractionAttempts = maxAttempts }),
        _logger.Object);

    private static IngestPlaudRecordingRequest Request() => new()
    {
        PlaudRecordingId = RecordingId,
        Name = "Weekly",
        PlaudCreatedAt = DateTime.UtcNow
    };

    private void SetupPlaud()
    {
        _repo.Setup(r => r.GetByPlaudIdAsync(RecordingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _stored);
        _repo.Setup(r => r.AddAsync(It.IsAny<MeetingTranscript>(), It.IsAny<CancellationToken>()))
            .Callback<MeetingTranscript, CancellationToken>((t, _) => _stored = t)
            .Returns(Task.CompletedTask);
        _repo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _plaud.Setup(c => c.GetFileDetailAsync(RecordingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlaudFileDetail { TranscriptAvailable = true, SummaryAvailable = true, AudioAvailable = true });
        _plaud.Setup(c => c.GetTranscriptAsync(RecordingId, It.IsAny<CancellationToken>())).ReturnsAsync("t");
        _plaud.Setup(c => c.GetSummaryAsync(RecordingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlaudSummaryResult("H", "s"));
    }

    [Fact]
    public async Task FirstFailure_CreatesFailureMarker_AndSecondPollSkipsExtraction()
    {
        SetupPlaud();
        _extractor.Setup(e => e.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MeetingTaskExtractionFailedException("bad", 3, "x"));
        var handler = CreateHandler();

        var first = await handler.Handle(Request(), CancellationToken.None);
        var second = await handler.Handle(Request(), CancellationToken.None);

        first.Success.Should().BeFalse();
        _stored.Should().NotBeNull();
        _stored!.Status.Should().Be(MeetingTranscriptStatus.ExtractionFailed);
        _stored.ExtractionFailureCount.Should().Be(1);
        _stored.PlaudRecordingId.Should().Be(RecordingId);
        second.Skipped.Should().BeTrue();
        _extractor.Verify(
            e => e.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _plaud.Verify(c => c.GetFileDetailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WithHigherCap_RetriesUntilCapThenSkips()
    {
        SetupPlaud();
        _extractor.Setup(e => e.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MeetingTaskExtractionFailedException("bad", 3, "x"));
        var handler = CreateHandler(maxAttempts: 2);

        await handler.Handle(request: Request(), CancellationToken.None);
        await handler.Handle(request: Request(), CancellationToken.None);
        var third = await handler.Handle(request: Request(), CancellationToken.None);

        _stored!.ExtractionFailureCount.Should().Be(2);
        third.Skipped.Should().BeTrue();
        _extractor.Verify(
            e => e.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task RetrySucceeding_FillsMarkerAndResetsCount()
    {
        SetupPlaud();
        _stored = new MeetingTranscript
        {
            Id = Guid.NewGuid(),
            PlaudRecordingId = RecordingId,
            Status = MeetingTranscriptStatus.ExtractionFailed,
            ExtractionFailureCount = 1
        };
        _extractor.Setup(e => e.ExtractAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MeetingExtractionResult(
                new List<ExtractedTask> { new("T", "D", "A", null) }, new List<string> { "A" }));

        var response = await CreateHandler(maxAttempts: 2).Handle(Request(), CancellationToken.None);

        response.Success.Should().BeTrue();
        _stored.Status.Should().Be(MeetingTranscriptStatus.PendingReview);
        _stored.ExtractionFailureCount.Should().Be(0);
        _stored.Tasks.Should().HaveCount(1);
    }

    [Fact]
    public async Task TransportFailure_CreatesNoMarker()
    {
        SetupPlaud();
        _plaud.Setup(c => c.GetTranscriptAsync(RecordingId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PlaudUpstreamUnavailableException(503, "down"));

        var act = () => CreateHandler().Handle(Request(), CancellationToken.None);

        await act.Should().ThrowAsync<PlaudUpstreamUnavailableException>();
        _stored.Should().BeNull();
        _repo.Verify(r => r.AddAsync(It.IsAny<MeetingTranscript>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
