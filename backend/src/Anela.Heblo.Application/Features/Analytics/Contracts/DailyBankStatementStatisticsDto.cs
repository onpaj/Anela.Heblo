namespace Anela.Heblo.Application.Features.Analytics.Contracts;

public class DailyBankStatementStatisticsDto
{
    public DateTime Date { get; set; }
    public int ImportCount { get; set; }
    public int TotalItemCount { get; set; }
}
