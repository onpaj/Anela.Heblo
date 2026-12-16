# Plaud diagnostics (PR 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. TDD for every task. Checkbox steps.

**Goal:** Make the Plaud ingest observable (CLI version, raw vs parsed row counts in production App Insights), pin the CLI, serialise all CLI calls, and add a read-only admin diagnostics endpoint. Spec: issue #4728 (Paperclip ANE-106). **No ingest fix** (PR 2).

**Architecture:** Adapter (`Anela.Heblo.Adapters.Plaud`) implements new Application interface `IPlaudDiagnosticsClient`; handler `GetPlaudDiagnostics` in `Features/MeetingTasks/UseCases/`; thin controller `PlaudDiagnosticsController`; new feature `Admin_IntegrationDiagnostics` from `access-matrix.json`.

## Decisions (made from code/CLI source, recorded here)
- CLI 0.3.20 output (read from the published package): `recent` = blank line, `Recordings in the last N days: X`, blank, rows `  id  name  date  duration`; empty = `No recordings in the last N days.`. `files` = `Files on this page: N`, header row (`ID NAME DATE DURATION`), a `─` separator line, rows, `Page N`. `plaud version` prints `plaud <v>`, `commit  <sha>`, `built   <ts>` and exits 0 (also when a newer version exists).
- Diagnostics rows for `files` skip: the `Files on this page:` line, the header row (first token `ID`), separator lines (only `─-+| ` chars), `Page N`. `recent` skips the header line only.
- **Deviation from spec §3 (false-positive guard):** the Error "output but nothing parsed" is not raised when the header says `ReportedCount == 0` and there are no rows (that is a legitimate empty list, not a parse failure). All other cases follow the spec.
- Parsing of the ingest list is unchanged (no ANSI stripping there; ANSI only sets the `ansi` flag on dropped-row shapes). The diagnostics endpoint strips ANSI before parsing.
- Lock: one `SemaphoreSlim(1,1)` per `PlaudCliClient` instance (singleton = process-wide) around every token-using CLI call incl. retry and Key Vault sync. `version` never takes it. Diagnostics acquires with `DiagnosticsLockTimeoutSeconds` (`MeetingTasksOptions`, default 30); if either command cannot get the lock -> `PlaudBusyException` -> 409.
- Version is cached only once read successfully (an `unknown` result is retried next time).
- Startup version log is a hosted service registered after `PlaudTokenBootstrapper`, bounded to 15 s, never throws.
- Validation of `days` / `filesPageSize` is in the controller (400), no new ErrorCodes range.

## Task 1 — Adapter: parser stats, logging, lock, version, diagnostics client
Files: `Adapters/Anela.Heblo.Adapters.Plaud/*`, new types in `Application/Features/MeetingTasks/Services/` (`IPlaudDiagnosticsClient`, `PlaudCliVersionInfo`, `PlaudDiagnosticCommandResult`, `PlaudOutputRow`, `PlaudParseStats`, `PlaudDroppedRowShape`, `PlaudBusyException`, `PlaudOutputRedactor`), tests in `Anela.Heblo.Adapters.Plaud.Tests` and `Anela.Heblo.Tests`.
- [ ] Tests first: parser stats (ACs 3, 4, 5), redactor (AC 10), lock (AC 7), version parse + fallback + cache, diagnostics argument lists = only `version`/`recent`/`files` (AC 12), `ParseFilesOutput` unchanged.
- [ ] `PlaudOutputRedactor.Redact(string?, int maxLength)`: JWT-like `eyJ...`, `Bearer ...`, `access_token`/`refresh_token` values, base64/hex runs > 40 chars.
- [ ] `PlaudCliClient`: `ParseRecentOutput` -> rows + stats; `ListRecentAsync` logs the Information line (cliVersion, days, stdoutLength, noRecordingsMessage, reportedCount, rawRowCount, parsedCount, exitCode) and Error/Warnings per spec §3; log args never contain names/ids (only shapes).
- [ ] Lock + capture of exit code/stderr/duration; implement `IPlaudDiagnosticsClient` (`GetCliVersionAsync`, `RunRecentAsync`, `RunFilesAsync`); register in DI (same singleton instance for `IPlaudClient` and `IPlaudDiagnosticsClient`); `PlaudCliVersionLogger` hosted service (Warning `Plaud CLI version {Version} (commit {Commit}, built {Built})`).

## Task 2 — Application + API: handler, repository, endpoint, permission
- [ ] Tests first: handler (AC 11 flags, masked names `name(len=N)#hex6`, no names anywhere, heblo stats, busy -> exception), controller (400 ranges, 409 body, 200), `access-matrix` consistency tests.
- [ ] `IMeetingTranscriptRepository`: `GetExistingPlaudIdsAsync`, `GetDeletedPlaudIdsAsync`, `GetIngestStatsAsync` (+ implementation).
- [ ] `GetPlaudDiagnosticsRequest/Handler/Response` (classes), controller `api/admin/plaud/diagnostics`, `[FeatureAuthorize(Feature.Admin_IntegrationDiagnostics)]`, one Information log per call (caller id, days, exit codes).
- [ ] `access-matrix.json`: feature `Admin_IntegrationDiagnostics` (label "Diagnostika integrací", read only), seed role `admin.integration_diagnostics.read` into `Spravce`; regenerate generated files with the `AccessMatrixGen` tool (Debug build runs it).
- [ ] `MeetingTasksOptions.DiagnosticsLockTimeoutSeconds`.

## Task 3 — Dockerfile, logging config, docs
- [ ] Dockerfile `ARG PLAUD_CLI_VERSION=0.3.20`, `npm install -g @plaud-ai/cli@${PLAUD_CLI_VERSION}` + `plaud version`, comment why pinned.
- [ ] `appsettings.Production.json` and `appsettings.Staging.json`: `Information` for `Anela.Heblo.Adapters.Plaud.PlaudCliClient` and `Anela.Heblo.Application.Features.MeetingTasks.Infrastructure.Jobs.PlaudPollingJob` in `Logging:LogLevel` and `Logging:ApplicationInsights:LogLevel`; also `Anela.Heblo.Adapters.Plaud.PlaudCliVersionLogger` (the start-up line is Warning, so not strictly needed).
- [ ] `docs/processes/sync-plaud-recordings.md` (log lines, endpoint, pin, lock, rollout steps), `docs/processes/module-meeting-tasks.md` if it lists the API, `docs/processes/module-authorization.md`/`calc-permission-resolution.md` if they list features; `python3 scripts/process-docs/check.py index`.

## Verification
`dotnet build`, `dotnet format --verify-no-changes`, `dotnet test --filter` on Plaud/MeetingTasks/Authorization tests, FE `npm run build` (generated TS changes) + lint. Docker build check is run in CI/staging; locally `docker build` if available.
