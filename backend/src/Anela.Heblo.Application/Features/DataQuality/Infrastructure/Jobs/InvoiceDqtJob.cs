using Anela.Heblo.Application.Features.DataQuality.Services;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.DataQuality;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.DataQuality.Infrastructure.Jobs;

public class InvoiceDqtJob : DqtJobBase
{
    private readonly IInvoiceDqtJobRunner _jobRunner;

    public override RecurringJobMetadata Metadata { get; } = new()
    {
        JobName = "daily-invoice-dqt",
        Category = RecurringJobCategory.DataQuality,
        DisplayName = "Daily Invoice Data Quality Test",
        Description = "Compares issued invoices between Shoptet and ABRA Flexi for the previous day",
        CronExpression = "0 5 * * *", // Daily at 5:00 AM
        DefaultIsEnabled = true
    };

    public InvoiceDqtJob(
        IDqtRunRepository repository,
        IInvoiceDqtJobRunner jobRunner,
        IRecurringJobStatusChecker statusChecker,
        TimeProvider timeProvider,
        ILogger<InvoiceDqtJob> logger)
        : base(repository, statusChecker, timeProvider, logger)
    {
        _jobRunner = jobRunner;
    }

    protected override DqtTestType TestType => DqtTestType.IssuedInvoiceComparison;

    protected override DateOnly GetTargetDate(DateOnly today) => today.AddDays(-1);

    protected override Task RunAsync(Guid runId, CancellationToken cancellationToken)
        => _jobRunner.RunAsync(runId, cancellationToken);
}
