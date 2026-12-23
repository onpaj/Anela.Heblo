namespace Anela.Heblo.Domain.Features.MeetingTasks;

public enum MeetingTranscriptStatus
{
    PendingReview = 1,
    Approved = 2,
    PartiallyApproved = 3,
    /// <summary>Task extraction failed; the transcript is a failure marker with no proposed tasks. Use reimport to retry manually.</summary>
    ExtractionFailed = 4
}
