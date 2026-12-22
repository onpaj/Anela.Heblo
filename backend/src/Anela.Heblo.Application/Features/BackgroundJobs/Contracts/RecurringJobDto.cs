using Anela.Heblo.Domain.Features.BackgroundJobs;

namespace Anela.Heblo.Application.Features.BackgroundJobs.Contracts;

public class RecurringJobDto
{
    public string JobName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public RecurringJobCategory Category { get; set; } = RecurringJobCategory.Uncategorized;
    public string CronExpression { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public DateTime LastModifiedAt { get; set; }
    public string LastModifiedBy { get; set; } = string.Empty;
    public DateTime? NextRunAt { get; set; }

    /// <summary>
    /// True when an <c>IRecurringJob</c> implementation with this job name is registered in the running app.
    /// False for stored rows whose adapter is not configured or whose job was removed from code.
    /// </summary>
    public bool IsRegistered { get; set; }
}
