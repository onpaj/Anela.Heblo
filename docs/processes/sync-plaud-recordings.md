---
process: sync-plaud-recordings
kind: sync
module: meeting-tasks
summary: Every 5 minutes pulls finished Plaud meeting recordings (transcript + AI summary) into MeetingTranscripts and has Claude extract participants and proposed action items into ProposedTasks for human review; also covers the manual re-import.
owns:
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Infrastructure/Jobs/PlaudPollingJob.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/IngestPlaudRecording/**
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/ReimportMeetingTranscript/**
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/ClaudeMeetingTaskExtractor.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/IMeetingTaskExtractor.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/MeetingTaskExtractionFailedException.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/MeetingUserDirectory.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/IMeetingUserDirectory.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/MeetingUser.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/IPlaudClient.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/Plaud*.cs
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/MeetingTasksOptions.cs
  - backend/src/Adapters/Anela.Heblo.Adapters.Plaud/**
  - backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/GetPlaudDiagnostics/**
  - backend/src/Anela.Heblo.API/Controllers/PlaudDiagnosticsController.cs
  - backend/src/Anela.Heblo.API/meeting-users.json
verified_at: "48f04faf"
related:
  - feed-meeting-tasks-to-planner
---

# Plaud recordings → meeting notes and proposed tasks

## Purpose
Turns meetings recorded on the Plaud voice recorder into meeting notes in Heblo (**Porady**,
page `/automation/meeting-tasks`): the full transcript, Plaud's AI summary, the list of
participants and a list of **proposed action items** with an assignee and due date. Nothing
is sent anywhere automatically — the proposed tasks wait in state *Pending* until someone with
write access approves or rejects them and sends the approved ones to Microsoft Planner
(`feed-meeting-tasks-to-planner`).

The same data is readable by Claude through the MCP tools `ListMeetings`, `GetMeetingSummary`,
`GetMeetingTranscript` and `GetMeetingTasks`, and Mind maps (module MindMaps) can attach a
meeting as input.

## Trigger
- **Hangfire job `plaud-polling`**, cron `*/5 * * * *` (every 5 minutes), category
  Integrations, display name "Plaud — pull meeting transcripts". `DefaultIsEnabled = false`:
  it does nothing until enabled in Recurring Jobs (the check runs at the start of each run).
  `[AutomaticRetry(Attempts = 0)]` — a failed run is not retried; the next cron tick is the retry.
- **Manual re-import** — button on the meeting detail page →
  `POST /api/meeting-tasks/{transcriptId}/reimport` (requires `anela.meetings.write`).

## Data flow
Polling run (`PlaudPollingJob` → MediatR `IngestPlaudRecordingRequest` per recording):
1. `plaud recent --days {MeetingTasks:MaxRecordingAgeDays}` (Plaud CLI, `PlaudCliClient`) lists
   recordings of the last 7 days: id, name, date. Ids arrive as `of_<32 hex>` and are stored
   **without** the `of_` prefix; rows whose id is not 32 lowercase hex chars are ignored.
2. For each recording (`IngestPlaudRecordingHandler`):
   1. Skip if `public."MeetingTranscripts"` already has that `PlaudRecordingId`.
   2. Skip if `public."DeletedPlaudRecordings"` has it (a user deleted the meeting — never re-import).
   3. `plaud file of_<id>` — skip ("not yet generated") unless both `transcript` and `summary`
      report `available`.
   4. `plaud transcript of_<id> -o <tmp>` → plain-text transcript.
   5. `plaud summary of_<id> -o <tmp>` → JSON; `header.headline` = headline,
      `ai_content` = Markdown summary (non-JSON output is taken as the summary verbatim).
   6. Claude extraction (`ClaudeMeetingTaskExtractor`, below) → participants + tasks.
   7. Insert one `MeetingTranscripts` row (status `PendingReview`, access `Private`,
      `ReceivedAt` = now UTC) and one `ProposedTasks` row per task (status `Pending`,
      `IsManuallyAdded = false`), in one `SaveChanges`.
3. After every successful CLI call the on-disk Plaud token is mirrored to Key Vault (see
   Configuration / quirks).

Manual re-import (`ReimportMeetingTranscriptHandler`) on an existing meeting:
`file` check (refused with BusinessRuleViolation if not generated) → transcript → summary →
`plaud recent --days N` (N = days since the recording, 1–365) to re-read the recording name →
overwrite `RawTranscript`, `Summary`, `Subject` (name, else headline, else unchanged) and
`Participants` → re-run extraction → **delete all `Pending` tasks** and insert the new ones.
`Approved` and `Rejected` tasks (incl. their Planner link) are kept. Status and access are
not changed.

## Logic & formulas
- **Subject** = recording name set in Plaud; if empty, the summary headline.
- **`PlaudCreatedAt`** = the date column of `plaud recent` (date only, no time); unparseable →
  `0001-01-01`. The list is ordered by it, newest first.
- **Extraction prompt** (Czech) asks Claude to return only JSON
  `{participants: [...], tasks: [{title, description, assignee, assigneeEmail, dueDate}]}`.
  The user message is `Souhrn: <summary>\n\nTranskript: <transcript>`; `MaxOutputTokens` 8192.
  The system prompt lists every user from `meeting-users.json` as `DisplayName (přezdívky: …) → email`
  and tells Claude to pick `assigneeEmail` only from that list.
- **Parsing**: Markdown code fences are stripped; if the text is not valid JSON, the first
  balanced `{…}` object inside it is tried. A response is rejected if it is not JSON or any
  task has an empty title. Participants are trimmed and de-duplicated case-insensitively.
  Zero tasks is a valid result (logged as a warning).
- **Retries**: up to 3 Claude calls. All 3 invalid → `MeetingTaskExtractionFailedException`
  → the recording is **not stored** (polling: counted as failed, retried on the next run;
  re-import: returns error `Exception`). A transport error (HTTP/timeout) on the **3rd** call
  instead returns an empty result → the meeting is stored with no tasks and no participants.
- **Assignee e-mail**: Claude's `assigneeEmail` if given; otherwise `meeting-users.json` lookup
  of the `assignee` name — exact case-insensitive match on display name or alias, and for
  names like "Jana & Petr" / "Jana, Petr" the first part that matches. No match → `null`
  (the task cannot be sent to Planner until someone picks a user).
- **Due date**: whatever ISO date Claude returns, else `null`. Not validated.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| Recurring job `plaud-polling` enabled | off (`DefaultIsEnabled = false`) | Master switch, Recurring Jobs page |
| `MeetingTasks:MaxRecordingAgeDays` | 7 | Polling look-back window in days |
| `MeetingTasks:UpstreamFailureAlertThreshold` | 12 | Consecutive polling runs failing on a Plaud upstream 5xx before an Error is logged (and again at every multiple); `<= 0` disables the escalation |
| `MeetingTasks:UserDirectoryPath` | `meeting-users.json` (21 users in repo) | People list for assignee matching; relative to the app directory, read once at start |
| `Plaud:CliExecutablePath` | `plaud` | Plaud CLI, installed in the Dockerfile as `@plaud-ai/cli@${PLAUD_CLI_VERSION}` (pinned, see Plaud CLI pin) |
| `Plaud:ProcessTimeoutSeconds` | 60 | Per CLI call; on timeout the process tree is killed |
| `Plaud:TokensJson` | empty (secret, KV `Plaud--TokensJson`) | Seeds `~/.plaud/tokens.json` at startup (`PlaudTokenBootstrapper`) |
| `Plaud:MaxRecordingAgeDays` | 7 | **Unused** — the job reads `MeetingTasks:MaxRecordingAgeDays` |
| `KeyVault:Uri` | env-specific | When set, rotated Plaud tokens are written back to KV secret `Plaud--TokensJson` |
| `KnowledgeBase:ChatModel` | `claude-sonnet-5-5` | Model of the shared Anthropic chat client used for extraction |
| `Anthropic:ApiKey`, `Anthropic:HttpTimeoutSeconds` | secret, 180 | Claude access and per-call timeout |

## Diagnostics, logging and CLI pin
Added after the 2026-12-09 incident (no new meeting reached Heblo while `plaud-polling` kept
ending as Succeeded). Diagnostics only; they do not change what is ingested.

**Plaud CLI pin.** The Dockerfile (runtime stage) has `ARG PLAUD_CLI_VERSION=0.3.20` and runs
`npm install -g @plaud-ai/cli@${PLAUD_CLI_VERSION} && plaud version` in one `RUN`, so the build
fails if the CLI is missing or broken. The pin is deliberate: before it, the installed version
depended on when the Docker layer cache was last rebuilt. Bump it on purpose and test the new
version on staging first. `plaud version` makes a 2 s-bounded update check over the network and
exits 0 even when a newer version exists, so it never fails the build for that reason.

**Process-wide lock.** Every CLI call that may use the token (`recent`, `files`, `file`,
`transcript`, `summary`, including the retry after a token refresh and the Key Vault sync) runs
inside one process-wide `SemaphoreSlim(1,1)` in `PlaudCliClient`, so two CLI processes never
rotate the refresh token at the same time. The job waits for the lock without a timeout.
`plaud version` does not take the lock (it does not touch the token).

**Log lines** (categories `PlaudCliClient` and `PlaudPollingJob` are set to `Information` in
`appsettings.Production.json` and `appsettings.Staging.json`, both in `Logging:LogLevel` and
`Logging:ApplicationInsights:LogLevel`; remove those two keys to go back to Warning). None of
them contains a recording name, id or meeting content.
| Level | Message | When |
|---|---|---|
| Warning | `Plaud CLI version {Version} (commit {Commit}, built {Built})` | Once at start-up after `PlaudTokenBootstrapper` (Warning so it is visible in production). A failure to read the version is also a Warning and never stops start-up |
| Information | per-run line with CLI version, days, `StdoutLength`, `NoRecordingsMessage`, `ReportedCount`, `RawRowCount`, `ParsedCount`, exit code | After every `plaud recent` (about every 5 minutes) |
| Information | `{Ready} recording(s) found to ingest` and `{JobName} complete. {Ingested} new recordings ingested, {Skipped} already known, ...` | Every job run (visible in production since the override) |
| Error | `Plaud CLI returned output but no recording could be parsed` | `StdoutLength > 0`, no `No recordings in the last` message, `ParsedCount = 0` and not (`ReportedCount = 0` with `RawRowCount = 0`); carries the diagnostics and up to 3 `DroppedRowShapes` (token count, first-token length and char-class pattern, ANSI flag; never text) |
| Warning | `Plaud CLI rows dropped by parser` | `0 < ParsedCount < RawRowCount` |
| Warning | output format changed (header count differs) | `ReportedCount` is not null and differs from `RawRowCount` |

The false-positive exceptions, where no Error is logged (the job still ingests whatever was parsed and still ends as Succeeded):
- The output is `No recordings in the last N days.`: `NoRecordingsMessage = true`, `ParsedCount = 0`.
- The header says `Recordings in the last N days: 0` and there are no rows: `NoRecordingsMessage` stays `false`, `ReportedCount = 0`, `RawRowCount = 0`, `ParsedCount = 0`; the Error is suppressed by that condition.

App Insights (Logs) examples:
```kusto
// CLI version at start-up
traces | where message startswith "Plaud CLI version" | order by timestamp desc
// per-run counts of plaud recent
traces | where customDimensions.CategoryName == "Anela.Heblo.Adapters.Plaud.PlaudCliClient"
       | where severityLevel == 1 | order by timestamp desc
// parser problems
traces | where message has_any ("no recording could be parsed", "rows dropped by parser")
       | order by timestamp desc
// job summary
traces | where customDimensions.CategoryName endswith "PlaudPollingJob" and message has "complete."
```

**Diagnostics endpoint** `GET /api/admin/plaud/diagnostics?days=14&filesPageSize=50`
(`PlaudDiagnosticsController`, handler `GetPlaudDiagnostics`). `days` 1-365 (default 14),
`filesPageSize` 10-100 (default 50); out of range → 400. It runs `plaud version`, `plaud recent
--days N` and `plaud files --page 1 --page-size N` through `PlaudCliClient` (same lock, token
refresh and Key Vault sync as the job) and never calls `transcript`, `summary`, `audio` or `file`.
- **Permission**: feature `Admin_IntegrationDiagnostics` (`admin.integration_diagnostics.read`,
  read-only, label "Diagnostika integrací"), seeded for `Spravce` only. No permission → 403.
  It is a separate feature so a service identity can get this endpoint without `Admin_Administration`.
- **Callers**: a web user with the permission, or an app-only client-credentials token of a
  service identity that has the permission (set up like `docs/integrations/marketing-agents-identity.md`).
  How a service identity gets the permission: not through the Entra app role (its `allowedMemberTypes` is `User`, like every generated role), but through a Heblo permission group. `PermissionClaimsTransformation` resolves the caller from the token `oid`, builds the `AppUser` from its group permissions and adds them as role claims for `[FeatureAuthorize]`. Put the service identity into a group that holds `admin.integration_diagnostics.read`.
- **Lock**: waits up to 30 s for the CLI lock; if the polling job holds it → **409** with
  `{ "error": "PlaudBusy", "message": "Plaud polling is running, try again in a minute." }`.
  A running job call is never interrupted.
- **Response** (200 even when a CLI call failed; the failure is in the body): `generatedAtUtc`;
  `cli` (`version`, `commit`, `built`); `recent` (`args`, `exitCode`, `durationMs`, `error`,
  `stderr`, `stats` = the counts above + `droppedRowShapes`, `rows`); `files` (same, with `rowCount`);
  `heblo` (`lastIngestedAtUtc`, `transcriptCount` of `MeetingTranscripts`). Each row has `lineNo`,
  `idRaw`, `idParsed`, `idShape`, `nameMasked`, `date`, `duration`, `parsed`, `alreadyInHeblo`,
  `deletedInHeblo` (the last two null when the id was not parsed).
- **Masking and redaction**: the recording name is never returned; `nameMasked` is
  `name(len=N)#hex6` (N = length, hex6 = first 6 hex of SHA-256 of the name) so the same recording
  can be recognised across calls. `stderr` (cut to 2,000 characters) and `error` are redacted:
  JWT-like strings (`eyJ...`), `Bearer ...`, `access_token`/`refresh_token` values and base64/hex
  strings over 40 characters. Read-only: nothing is written to the DB and no ingest is started.
  One Information line per call is logged (caller id, `days`, exit codes; not the output).
- **Rollout** (new permissions are not granted to existing groups automatically): after deploy,
  in `/admin/access` grant `Admin_IntegrationDiagnostics` (read) to `Spravce` — never run the seed
  with `--reset-group`. Creating a client-credentials service identity for an agent (e.g.
  IT-ProductOwner) with only this permission is an operations step outside the repo; its
  credentials go into Paperclip secrets, never into the repo.
- On staging do not call it before confirming staging does not share the production Plaud refresh
  token (a call can rotate it and break production polling).

## Runtime facts
- `plaud-polling` is enabled in production; on 2026-09-29 12:05–13:50 Prague runs took
  ~300–440 s each because Claude kept returning malformed JSON ("Meeting task extraction
  failed after 3 attempts") — agent memory `gotcha_hangfire_single_worker_starves_print` — 2026-09-29.
- Production Hangfire runs with a single worker (`WorkerCount = 1`), shared with print jobs —
  same source — 2026-09-29.
- On 2026-08-29/30 the Plaud API returned HTTP 500 to `plaud recent` for ~31 hours, failing every
  5-minute run (issue #4002) — GitHub issue #4002 — 2026-10-20.

## Known quirks
- **A recording whose extraction fails is retried on every run for 7 days.** Nothing is stored
  on failure, so each 5-minute run repeats the CLI calls and up to 3 Claude calls. With one
  Hangfire worker and no `DisableConcurrentExecution`, slow runs pile up and delay every other
  job — on 2026-09-29 manual picking-list prints waited 12–15 min and staff reported
  "printing does not work". After 7 days the recording silently drops out of the window and
  is never imported; re-import cannot rescue it because no meeting row exists.
- **Transport failure on the last attempt stores the meeting with zero tasks** and no
  participants; it is never re-extracted automatically. Use re-import.
- **Plaud auth recovery goes through Key Vault, not the App Service env var.** KV overrides the
  `Plaud__TokensJson` env var at startup. On CLI `AUTH_FAILED` the client refreshes the token
  once (`https://platform.plaud.ai/developer/api/oauth/third-party/access-token/refresh`,
  form-encoded), writes disk then KV, and retries; a second failure throws
  `PlaudAuthExpiredException` and fails the run. The CLI also rotates the refresh token during
  normal calls; `SyncToKeyVaultAsync` mirrors it to KV only when the file changed. Runbook:
  `docs/integrations/plaud-token-auto-refresh.md` (agent memory `gotcha_plaud_token_kv_wins`).
- **Failure counters undercount**: an exception from a Plaud CLI call for one recording is
  logged and skipped but not added to the run's `failed` count. A failure of the initial
  `plaud recent` call other than a Plaud upstream 5xx (see next bullet) fails the whole run
  (Hangfire Failed, no retry).
- **Plaud upstream 5xx does not fail the run.** A CLI `API error: 5xx` is raised as
  `PlaudUpstreamUnavailableException`; `PlaudPollingJob` logs a Warning, ends the run as
  Succeeded and retries on the next tick. A consecutive-failure counter
  (`PlaudPollingHealthTracker`) logs an Error once per multiple of
  `MeetingTasks:UpstreamFailureAlertThreshold` consecutive failing runs and resets on the next
  successful list. The counter is in-memory and resets on app restart. Auth failures
  (`PlaudAuthExpiredException`) and other CLI errors still fail the run.
- **Re-import can duplicate tasks**: it keeps Approved/Rejected tasks and adds a fresh
  extraction, which usually proposes the same items again as Pending. A task that was sent to
  Planner and later switched back to Pending is deleted by re-import (its Planner task stays).
- **Deleted meetings stay deleted** even if the recording is still in Plaud (tombstone in
  `DeletedPlaudRecordings`, unique on `PlaudRecordingId`).
- **New meetings are Private**: read-only users (`anela.meetings.read`) do not see them until a
  writer changes access — see `module-meeting-tasks`.
- **`meeting-users.json` is baked into the image** (copied to output by `Anela.Heblo.API.csproj`);
  adding a person needs a code change and deploy. Missing or malformed file → empty directory
  (logged as error), Claude is told to set no e-mails.
- Two leftover files in the adapter (`IPlaudClient.cs`, `PlaudRecordingSummary.cs`) contain
  only comments; the real types live in `Application/Features/MeetingTasks/Services`.
- **The CLI timeout kill must never throw.** `PlaudCliClient` kills the CLI process tree from a
  `CancellationToken` callback (after `ProcessTimeoutSeconds`, default 60 s). That callback runs on a
  timer thread, so an exception escaping it terminates the whole host. Until #4462 an unguarded
  `Process.Kill` on an already-exited process threw `InvalidOperationException` and caused the
  2026-10-09 production outage (container exit 139, ~3 min restarts, 502/503). The kill now goes
  through `TryKillProcessTree`, which swallows and logs kill failures, and the registration is
  disposed before the `Process`.

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/Infrastructure/Jobs/PlaudPollingJob.cs` — job id, cron, loop
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/IngestPlaudRecording/IngestPlaudRecordingHandler.cs` — skip rules and row creation
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/ClaudeMeetingTaskExtractor.cs` — prompt, parsing, retries
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/ReimportMeetingTranscript/ReimportMeetingTranscriptHandler.cs` — manual re-import
- `backend/src/Adapters/Anela.Heblo.Adapters.Plaud/PlaudCliClient.cs` — CLI commands, output parsing, auth retry
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/UseCases/GetPlaudDiagnostics/` — diagnostics endpoint handler
- `backend/src/Adapters/Anela.Heblo.Adapters.Plaud/PlaudTokenRefresher.cs` — token refresh and Key Vault mirroring
- `backend/src/Anela.Heblo.Application/Features/MeetingTasks/Services/MeetingUserDirectory.cs` — name/alias → e-mail
