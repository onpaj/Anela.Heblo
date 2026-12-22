using Anela.Heblo.Application.Features.DataQuality.Services;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

public class ProductPairingDqtJob : DqtJobBase
{
    private readonly IDriftDqtJobRunner _jobRunner;

    public override RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "daily-product-pairing-dqt",
        Category = RecurringJobCategory.DataQuality,
        DisplayName = "Daily Product Pairing Data Quality Test",
        Description = "Compares product pairing between Shoptet and ABRA Flexi for the current day",
        CronExpression = "0 6 * * *", // Daily at 6:00 AM
        DefaultIsEnabled = true
    };

    public ProductPairingDqtJob(
        IDqtRunRepository repository,
        IDriftDqtJobRunner jobRunner,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger<ProductPairingDqtJob> logger)
        : base(repository, statusChecker, timeProvider, logger)
    {
        _jobRunner = jobRunner;
    }

    protected override DqtTestType TestType => DqtTestType.ProductPairing;

    protected override DateOnly GetTargetDate(DateOnly today) => today;

    protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        => _jobRunner.RunAsync(runId, cancellationToken);
}
