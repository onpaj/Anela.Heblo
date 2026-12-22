namespace Anela.Heblo.Domain.Features.Invoices;

/// <summary>
/// Which date field is used to group issued invoices into daily counts.
/// </summary>
public enum InvoiceCountDateType
{
    /// <summary>InvoiceDate (when the invoice was issued).</summary>
    InvoiceDate,

    /// <summary>LastSyncTime (when the invoice was imported into our system).</summary>
    LastSyncTime
}
