using Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Anela.Heblo.Tests.Features.DataQuality;

public class DqtJobBaseTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 8, 2, 0, 30, 0, TimeSpan.Zero);

    private readonly Mock<IDqtRunRepository> _repositoryMock = new();
    private readonly Mock<IRecurringJobStatusChecker> _statusCheckerMock = new();
    private readonly Mock<TimeProvider> _timeProviderMock = new();

    private sealed class TestJob : DqtJobBase
    {
        private readonly int _offsetDays;
        public List<Guid> RunnerCalls { get; } = new();

        public TestJob(
            IDqtRunRepository repository,
            IRecurringJobStatusChecker statusChecker,
            TimeProvider timeProvider,
            int offsetDays)
            : base(repository, statusChecker, timeProvider, NullLogger.Instance)
        {
            _offsetDays = offsetDays;
        }

        public override RecurringJobMetadata Metadata { get; } = new()
        {
            JobName = "test-dqt",
            Category = RecurringJobCategory.DataQuality,
            DisplayName = "Test",
            Description = "Test",
            CronExpression = "0 5 * * *",
            DefaultIsEnabled = true
        };

        protected override DqtTestType TestType => DqtTestType.ProductPairing;

        protected override DateOnly GetTargetDate(DateOnly today) => today.AddDays(_offsetDays);

        protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        {
            RunnerCalls.Add(runId);
            return Task.CompletedTask;
        }
    }

    public DqtJobBaseTests()
    {
        _timeProviderMock.Setup(x => x.GetUtcNow()).Returns(FixedNow);
        _repositoryMock
            .Setup(r => r.AddAsync(It.IsAny<DqtRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DqtRun run, CancellationToken _) => run);
        _repositoryMock.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
    }

    private TestJob CreateJob(bool enabled, int offsetDays)
    {
        _statusCheckerMock
            .Setup(s => s.IsJobEnabledAsync("test-dqt", It.IsAny<CancellationToken>(), true))
            .ReturnsAsync(enabled);
        return new TestJob(_repositoryMock.Object, _statusCheckerMock.Object, _timeProviderMock.Object, offsetDays);
    }

    [Fact]
    public async Task ExecuteAsync_Disabled_SkipsPersistAndRunner()
    {
        var job = CreateJob(enabled: false, offsetDays: 0);

        await job.ExecuteAsync(CancellationToken.None);

        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<DqtRun>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(job.RunnerCalls);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(-1, 1)]
    public async Task ExecuteAsync_Enabled_PersistsScheduledRunForTargetDateAndInvokesRunner(int offset, int expectedDay)
    {
        var job = CreateJob(enabled: true, offsetDays: offset);
        var expected = new DateOnly(2026, 8, expectedDay);

        await job.ExecuteAsync(CancellationToken.None);

        _repositoryMock.Verify(
            r => r.AddAsync(
                It.Is<DqtRun>(run =>
                    run.TestType == DqtTestType.ProductPairing &&
                    run.TriggerType == DqtTriggerType.Scheduled &&
                    run.DateFrom == expected && run.DateTo == expected),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(job.RunnerCalls);
    }
}
