using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

/// <summary>
/// Common flow of all scheduled DQT jobs: skip when disabled, resolve the target date,
/// persist a Scheduled <see cref="DqtRun"/> and hand it to the job-specific runner.
/// </summary>
public abstract class DqtJobBase : IRecurringJob
{
    private readonly IDqtRunRepository _repository;
    private readonly IRecurringJobStatusChecker _statusChecker;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    protected DqtJobBase(
        IDqtRunRepository repository,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _repository = repository;
        _statusChecker = statusChecker;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public abstract RecurringJobMetadata Metadata { get; }

    protected abstract DqtTestType TestType { get; }

    /// <summary>Date (used as both DateFrom and DateTo) to test, derived from today's UTC date.</summary>
    protected abstract DateOnly GetTargetDate(DateOnly today);

    protected abstract Task RunAsync(Guid runId, CancellationToken cancellationToken);

    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!await _statusChecker.IsJobEnabledAsync(Metadata.JobName))
        {
            _logger.LogInformation("Job {JobName} is disabled. Skipping execution.", Metadata.JobName);
            return;
        }

        var now = _timeProvider.GetUtcNow().DateTime;
        var targetDate = GetTargetDate(DateOnly.FromDateTime(now));

        _logger.LogInformation("Starting {JobName} for {Date}", Metadata.JobName, targetDate);

        var run = DqtRun.Start(TestType, targetDate, targetDate, DqtTriggerType.Scheduled, _timeProvider.GetUtcNow().DateTime);
        await _repository.AddAsync(run, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);

        await RunAsync(run.Id, cancellationToken);
    }
}
