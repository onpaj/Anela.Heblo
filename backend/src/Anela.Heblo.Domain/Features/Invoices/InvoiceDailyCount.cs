namespace Anela.Heblo.Domain.Features.Invoices;

/// <summary>
/// Number of issued invoices for a single day (Invoices-owned row type).
/// </summary>
public class InvoiceDailyCount
{
    public DateTime Date { get; set; }

    public int Count { get; set; }
}
