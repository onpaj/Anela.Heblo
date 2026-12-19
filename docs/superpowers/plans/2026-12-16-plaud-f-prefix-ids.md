# Plaud `f_` recording ids (issue #4730, ANE-111)

Spec: https://github.com/onpaj/Anela.Heblo/issues/4730 (11 acceptance criteria).

## Approach
1. `Domain/Features/MeetingTasks/PlaudRecordingId` – single static helper: `IsValid` (`^([a-z]+_)?[0-9a-f]{32}$`), `ToStoredId` (`of_` stripped, other prefixes kept), `ToCliId` (bare → `of_`, prefixed as is), `HexPart`.
2. `PlaudCliClient.ParseFilesOutput(output, ILogger? = null)` – validates via helper, stores via `ToStoredId`, logs one shape-only Warning per skipped data line (header line and empty output stay silent). `ListRecentAsync` passes its logger so the Warning reaches App Insights.
3. `ToCliRecordingId` delegates to `ToCliId`.
4. `MeetingTranscriptRepository.ExistsByPlaudIdAsync` / `IsPlaudRecordingDeletedAsync` match `== hex || EndsWith("_" + hex)`; `ReimportMeetingTranscriptHandler` compares names by hex part. No migration, no index change.
5. Docs: `docs/processes/sync-plaud-recordings.md`. Backfill runbook (spec §5) lives in the PR description (human step, not code).

## Tests (TDD)
Parser (f_/of_/bare/mixed/invalid + logger asserts no raw values), `ToCliRecordingId` theory, CLI arguments via shell shim (file/transcript/summary), repository hex matching (both directions, both tables), ingest of `f_` (create then skip), reimport of stored `f_`, `PlaudRecordingId` unit tests.

## Out of scope
Empty-polling alert and CLI version logging (#4728 / PR #4729, which also edits `PlaudCliClient` – expect a merge conflict in `ParseFilesOutput`/`ListRecentAsync`), removal of unused `Plaud:MaxRecordingAgeDays`.
