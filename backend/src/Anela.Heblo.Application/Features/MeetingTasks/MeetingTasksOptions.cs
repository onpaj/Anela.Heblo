using System.ComponentModel.DataAnnotations;

namespace Anela.Heblo.Application.Features.MeetingTasks;

public class MeetingTasksOptions
{
    public const string SectionName = "MeetingTasks";

    // [Required] rejects null/empty. In non-mock-auth mode MeetingTasksModule also validates
    // that the value is not the "CONFIGURE_IN_USER_SECRETS" placeholder.
    [Required]
    public string PlannerPlanId { get; set; } = string.Empty;

    public string? PlannerBucketId { get; set; }

    /// <summary>
    /// Path to the static user-directory JSON file. Relative paths are resolved
    /// against the application base directory.
    /// </summary>
    public string UserDirectoryPath { get; set; } = "meeting-users.json";

    /// <summary>
    /// How many days back the Plaud polling job looks for recordings to ingest.
    /// </summary>
    public int MaxRecordingAgeDays { get; set; } = 7;

    /// <summary>
    /// Maximum number of automatic task-extraction attempts per recording (one attempt = one polling
    /// run in which extraction failed on content/parse). Once reached, the recording is kept as an
    /// ExtractionFailed marker and only retried manually via reimport. Default 1 = no automatic retry.
    /// </summary>
    [Range(1, 100)]
    public int MaxExtractionAttempts { get; set; } = 1;

    /// <summary>
    /// Number of consecutive plaud-polling runs failing with an upstream 5xx after which an
    /// Error is logged (and then repeated every further N runs). 0 disables the escalation.
    /// </summary>
    public int UpstreamFailureAlertThreshold { get; set; } = 12;
}
