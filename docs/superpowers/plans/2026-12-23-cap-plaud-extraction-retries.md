# Cap PlaudPollingJob retries after extraction failure (#4809)

**Goal:** a recording whose task extraction fails with `MeetingTaskExtractionFailedException` must not be re-extracted (and re-billed) on every 5-minute poll.

**Design**
- Failure marker = a stub `MeetingTranscript` (existing convention: one row per Plaud recording, unique `PlaudRecordingId`) with new status `ExtractionFailed` and new column `ExtractionFailureCount` (EF migration `AddMeetingTranscriptExtractionFailureCount`). Summary and raw transcript are stored, no tasks.
- `MeetingTasksOptions.MaxExtractionAttempts` (default 1 = no automatic retry after the first failed run, resolving the muddled AC3 wording).
- `IngestPlaudRecordingHandler`: looks up by Plaud id; any existing row except an `ExtractionFailed` marker below the cap is skipped before any Plaud/Claude call (debug log). On extraction failure it creates/increments the marker and logs one Warning when the cap is reached. A successful retry (cap > 1) fills the marker in.
- Transport/upstream failures (`PlaudUpstreamUnavailableException`, HTTP errors) are thrown outside the `catch` and create no marker.
- `ReimportMeetingTranscriptHandler`: on success, an `ExtractionFailed` transcript becomes `PendingReview` and the count resets. The marker stays visible in the list (frontend badge "Extrakce selhala").

**Tests:** first failure creates marker; second poll skips extraction; cap > 1 retries until cap; successful retry fills marker; transport failure creates no marker; reimport on a marker clears it.
