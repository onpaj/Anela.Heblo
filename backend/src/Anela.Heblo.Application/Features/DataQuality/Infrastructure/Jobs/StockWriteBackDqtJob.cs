using Anela.Heblo.Application.Features.DataQuality.Services;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

public class StockWriteBackDqtJob : DqtJobBase
{
    private readonly IDriftDqtJobRunner _jobRunner;

    public override RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "daily-stock-writeback-dqt",
        Category = RecurringJobCategory.DataQuality,
        DisplayName = "Daily Stock Write-Back Data Quality Test",
        Description = "Reconciles stock write-back between Shoptet and ABRA Flexi for the previous day",
        CronExpression = "0 7 * * *", // Daily at 7:00 AM
        DefaultIsEnabled = true
    };

    public StockWriteBackDqtJob(
        IDqtRunRepository repository,
        IDriftDqtJobRunner jobRunner,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger<StockWriteBackDqtJob> logger)
        : base(repository, statusChecker, timeProvider, logger)
    {
        _jobRunner = jobRunner;
    }

    protected override DqtTestType TestType => DqtTestType.StockWriteBackReconciliation;

    protected override DateOnly GetTargetDate(DateOnly today) => today.AddDays(-1);

    protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        => _jobRunner.RunAsync(runId, cancellationToken);
}
