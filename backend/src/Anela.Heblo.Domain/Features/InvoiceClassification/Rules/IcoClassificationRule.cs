namespace Anela.Heblo.Domain.Features.InvoiceClassification.Rules;

public class IcoClassificationRule : IClassificationRule
{
    public string Identifier => "ICO";
    public string DisplayName => "IČO";
    public string Description => "Porovnání IČO firmy";

    public bool Evaluate(ReceivedInvoice invoice, string pattern)
    {
        return string.Equals(invoice.CompanyIco?.Trim(), pattern?.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}