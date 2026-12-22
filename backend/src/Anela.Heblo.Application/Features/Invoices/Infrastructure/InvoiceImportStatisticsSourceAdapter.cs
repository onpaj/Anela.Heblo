using Anela.Heblo.Domain.Features.Analytics;
using Anela.Heblo.Domain.Features.Invoices;

namespace Anela.Heblo.Application.Features.Invoices.Infrastructure;

internal sealed class InvoiceImportStatisticsSourceAdapter : IInvoiceImportStatisticsSource
{
    private readonly IIssuedInvoiceRepository _repository;

    public InvoiceImportStatisticsSourceAdapter(IIssuedInvoiceRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<DailyInvoiceCount>> GetDailyCountsAsync(
        DateTime startDate,
        DateTime endDate,
        ImportDateType dateType,
        CancellationToken cancellationToken = default)
    {
        var repositoryDateType = dateType switch
        {
            ImportDateType.InvoiceDate => InvoiceCountDateType.InvoiceDate,
            ImportDateType.LastSyncTime => InvoiceCountDateType.LastSyncTime,
            _ => throw new ArgumentOutOfRangeException(nameof(dateType), dateType, null)
        };

        var counts = await _repository.GetDailyCountsAsync(startDate, endDate, repositoryDateType, cancellationToken);

        return counts
            .Select(c => new DailyInvoiceCount { Date = c.Date, Count = c.Count })
            .ToList();
    }
}
