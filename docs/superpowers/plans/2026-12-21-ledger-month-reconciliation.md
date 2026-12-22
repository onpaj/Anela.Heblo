# ledger_entry month reconciliation (issue #4770) Implementation Plan

> Executed with subagent-driven development / TDD. Spec: GitHub issue #4770 (acceptance criteria 1-11).

**Goal:** make each checked accounting month of `flexi_raw.ledger_entry` equal to FlexiBee `ucetni-denik`
(delete rows FlexiBee no longer has, insert rows it has and we lack) and record the per-month result.

**Out of scope:** other entity syncs, the incremental algorithm, FinancialOverview, Metabase views.

## Decisions (gaps resolved from code/docs)

1. **ID list + `@rowCount` need raw HTTP.** `Rem.FlexiBeeSDK` 0.1.144 `ILedgerClient` only exposes
   `GetAsync` / `GetChangedSinceAsync` (full DTOs, errors swallowed into an empty list). A new thin
   `LedgerFlexiIdReader` calls `ucetni-denik.json?detail=custom:idUcetniDenik&add-row-count=true` through
   `IHttpClientFactory` + `FlexiBeeSettings` (same pattern as `FlexiProductPriceWriter`). It **throws** on any
   HTTP / parse failure, so a failed read can never look like "FlexiBee has no rows".
2. **Re-read** of a month uses the existing `ILedgerClient.GetAsync` window (like `BackfillAsync`) and the existing
   `LedgerSyncService.Map` / `UpsertBatchAsync` (made `internal`); the read happens fully **before** the DB transaction.
   Only fetched rows whose ID is in FlexiBee's ID set are upserted, and the fetch must cover every missing ID,
   otherwise the month is `FAILED` with nothing changed.
3. **Transaction per month** via `Database.CreateExecutionStrategy()` (the context uses a Polly execution strategy):
   upsert + `ExecuteDelete` + post-condition check (local ID set == FlexiBee ID set, else rollback + `FAILED`).
4. **Concurrency** (AC 8): Postgres session advisory lock on the analytics connection (`LedgerAdvisoryLock`),
   taken (blocking) by `LedgerSyncService.SyncAsync` / `BackfillAsync` and (try-lock, skip with warning) by the
   reconcile. Works across the Hangfire job, the CLI tool and multiple instances. No-op for non-Npgsql providers.
5. **Options** in a new `FlexiLedgerReconcile` section (`Enabled`, `CronExpression` `30 3 * * *`, `TimeZone`,
   `MonthsBack` 3, `FullPassDay` Sunday, `MaxDeleteShare` 0.10, `IdPageSize` 5000, `RequestTimeoutSeconds`,
   `ThrottleMilliseconds`); `InitialBackfillFrom` is reused from `FlexiAnalyticsSync`.
6. Views refreshed after any month that changed rows (`REPAIRED`), once at the end of the run, by the existing
   `FlexiAnalyticsSyncService.RefreshReadModelsAsync`, made public and exposed on `IFlexiAnalyticsSyncService` (behaviour
   unchanged; no separate refresher type).
7. Job fails (rethrows) when any month ended `FAILED` / `FAILED_GUARD` or on the hard `RequestTimeoutSeconds` stop, so Hangfire shows it; a spent `RunBudgetSeconds` or the `MaxMonthsPerRun` cap only defers months (run still succeeds, deferred count logged).
8. Migration `AddLedgerMonthCheck` in `AnalyticsDbContext`; applied manually like all migrations (project fact).

## Tasks

1. **Entity + migration** `flexi_raw.ledger_month_check` (`LedgerMonthCheck`, status constants).
2. **Pure decision logic** `LedgerMonthDiff` (sets -> toDelete/toInsert, guards: empty list, count != `@rowCount`,
   zero-rows-vs-local, delete share). Unit tests for every branch (TDD).
3. **`LedgerFlexiIdReader`** (HTTP, paging, parsing) + unit tests with a stub `HttpMessageHandler`.
4. **`LedgerAdvisoryLock`** + wire into `LedgerSyncService`.
5. **`LedgerReconciliationService`** (`ReconcileMonthAsync`, `ReconcileRangeAsync`) + Testcontainers integration tests
   (AC 1-5: repair, insert incl. empty `lastUpdate`, post-condition, FAILED on reader/ILedgerClient failure, guard).
6. **`FlexiLedgerReconcileJob`** + options + DI + job tests (month selection nightly/weekly, view refresh, failure rethrow).
7. **`--reconcile <from> <to>`** in `Anela.Heblo.FlexiAnalyticsBackfill`.
8. **Docs**: `docs/processes/sync-flexi-analytics.md`, job map (`module-background-jobs.md`), `INDEX` check.
9. Validation: `dotnet build`, `dotnet format`, relevant tests; PR; answer Thufir.
