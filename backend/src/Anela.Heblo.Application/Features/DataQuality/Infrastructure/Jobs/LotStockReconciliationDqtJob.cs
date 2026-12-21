using Anela.Heblo.Application.Features.DataQuality.Services;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

public class LotStockReconciliationDqtJob : DqtJobBase
{
    private readonly IDriftDqtJobRunner _jobRunner;

    public override RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "daily-lot-stock-dqt",
        Category = RecurringJobCategory.DataQuality,
        DisplayName = "Daily Lot/Stock Reconciliation Data Quality Test",
        Description = "Reconciles the sum of loaded stock lots against ERP on-hand stock for materials with expiration",
        CronExpression = "0 8 * * *", // Daily at 8:00 AM, after the earlier DQT checks
        DefaultIsEnabled = true
    };

    public LotStockReconciliationDqtJob(
        IDqtRunRepository repository,
        IDriftDqtJobRunner jobRunner,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger<LotStockReconciliationDqtJob> logger)
        : base(repository, statusChecker, timeProvider, logger)
    {
        _jobRunner = jobRunner;
    }

    protected override DqtTestType TestType => DqtTestType.LotSumVsErpStock;

    protected override DateOnly GetTargetDate(DateOnly today) => today;

    protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        => _jobRunner.RunAsync(runId, cancellationToken);
}
