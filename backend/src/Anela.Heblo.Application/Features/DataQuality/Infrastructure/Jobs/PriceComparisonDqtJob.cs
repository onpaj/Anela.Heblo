using Anela.Heblo.Application.Features.DataQuality.Services;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

public class PriceComparisonDqtJob : DqtJobBase
{
    private readonly IDriftDqtJobRunner _jobRunner;

    public override RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "daily-price-comparison-dqt",
        Category = RecurringJobCategory.DataQuality,
        DisplayName = "Daily Price Comparison Data Quality Test",
        Description = "Compares retail prices between Shoptet (source of truth) and ABRA Flexi",
        // The other DQT checks are deliberately staggered (05:00 invoices, 06:00 product
        // pairing, 07:00 stock write-back, 08:00 lot stock); 06:00 collided exactly with
        // product pairing, so this one runs after all of them.
        CronExpression = "0 9 * * *", // Daily at 9:00 AM, after the other DQT checks
        DefaultIsEnabled = true
    };

    public PriceComparisonDqtJob(
        IDqtRunRepository repository,
        IDriftDqtJobRunner jobRunner,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger<PriceComparisonDqtJob> logger)
        : base(repository, statusChecker, timeProvider, logger)
    {
        _jobRunner = jobRunner;
    }

    protected override DqtTestType TestType => DqtTestType.PriceComparison;

    protected override DateOnly GetTargetDate(DateOnly today) => today;

    protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        => _jobRunner.RunAsync(runId, cancellationToken);
}
