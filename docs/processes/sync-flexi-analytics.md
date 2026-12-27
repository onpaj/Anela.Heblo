---
process: sync-flexi-analytics
kind: sync
module: analytics
summary: Nightly copy of the Flexi (ABRA FlexiBee) general ledger, cost centres, accounting templates and contacts into Heblo_V3.flexi_raw, refreshing the month-grain views Metabase reports read; a second nightly job reconciles ledger months against FlexiBee (deletes and never-stamped rows).
owns:
  - backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/**
  - backend/src/Anela.Heblo.Persistence.Analytics/**
  - backend/tools/Anela.Heblo.FlexiAnalyticsBackfill/**
  - backend/src/Adapters/Anela.Heblo.Adapters.Flexi/FlexiAdapterServiceCollectionExtensions.cs
verified_at: "6ee1e32b6"
related: []
---

# Flexi ledger → flexi_raw (Metabase reporting)

## Purpose
Feeds Anela's reporting in Metabase (ADR-007: reports live in Metabase, never in the Heblo UI).
Answers questions such as "what did we spend per month / per cost centre / per account",
"marketing spend by category and supplier", "ad spend per channel (Meta, Google, S-klik)".
Metabase reads `Heblo_V3` as role `metabase_ro`, which can see only four materialized views:
`v_cost_monthly_total`, `v_cost_monthly_by_account`, `v_marketing_spend_monthly`,
`v_ad_spend_monthly`. Heblo's FinancialOverview reads **completed months** of the ledger from `ledger_entry` (`calc-financial-overview`, #4768) when their latest `ledger_month_check` is fresh and `OK`/`REPAIRED` (#4771; otherwise live), so its figures lag Flexi by up to one night. Heblo's own margin calculation does **not** read this data; it queries
FlexiBee live (see `calc-margins`).

## Trigger
- Hangfire recurring job `flexi-analytics-sync` (category Integrations), cron `0 3 * * *`,
  time zone Europe/Prague, `[AutomaticRetry(Attempts = 0)]` — a failed run is not retried; the
  next night resumes from the watermark. Can be triggered from the Recurring Jobs admin page.
- Hangfire recurring job `flexi-ledger-reconcile` (category Integrations), cron `30 3 * * *`
  Europe/Prague, `[AutomaticRetry(Attempts = 0)]`, hard stop
  `FlexiLedgerReconcile:RequestTimeoutSeconds` (1200 s), triggerable from the Recurring Jobs page. Nightly it
  reconciles the current month plus `MonthsBack` (3) previous months; from `FullPassDay` (Sunday, Prague
  time) every month from `InitialBackfillFrom` is also due. Production Hangfire has a single worker
  (`WorkerCount = 1`), so a run never holds it long: it does at most `MaxMonthsPerRun` (12) months and starts
  no new month after `RunBudgetSeconds` (600 s). Recent months go first, then due months least recently
  checked first; months left over (logged as `deferredToNextRun`) are resumed by the following nightly runs
  until every month was checked since the last `FullPassDay` (a month counts as due while its
  `ledger_month_check.checked_at` is older than that day). See "Month reconciliation".
- Registered only when `AnalyticsDatabase:ConnectionString` is non-empty; otherwise the whole
  stack (job, services, `AnalyticsDbContext`) is absent.
- By hand: `dotnet run --project backend/tools/Anela.Heblo.FlexiAnalyticsBackfill -- --incremental`
  runs exactly the nightly work; `-- <from> <to>` (yyyy-MM-dd) runs the historical ledger backfill;
  `-- --reconcile <from> <to>` reconciles every month the range touches (e.g. `--reconcile 2026-08-01 2026-12-31`
  to repair Aug–Dec 2026 after deploy), prints one line per month and refreshes the views if anything changed.

## Data flow
Source: FlexiBee REST via Rem.FlexiBeeSDK. Target: schema `flexi_raw` in `Heblo_V3`
(staging `Heblo_TST`), own `AnalyticsDbContext`, own migrations and `__EFMigrationsHistory`.

1. `FlexiAnalyticsSyncJob.ExecuteAsync` links the Hangfire token with a
   `RequestTimeoutSeconds` (120 s) timeout that bounds the **whole run**, then calls
   `FlexiAnalyticsSyncService.SyncAllAsync`.
2. The orchestrator runs the entity syncs in DI registration order, clearing the EF change
   tracker before each one:
   1. `ledger_entry` — `LedgerSyncService`: incremental, FlexiBee `ucetni-denik` filtered
      `lastUpdate gte (watermark − 1 h)` (first run: `InitialBackfillFrom`), ordered by
      `lastUpdate`, paged by `BatchSize` with `skip`.
   2. `department` — `DepartmentSyncService`: full refresh of cost centres (`stredisko`).
   3. `accounting_template` — `AccountingTemplateSyncService`: full refresh of předkontace.
   4. `contact` — `ContactSyncService`: full refresh of the address book (all four relation types).
3. Each entity upserts by `flexi_id` (existing rows updated in place, new rows added), keeps the
   full Flexi JSON in `raw_payload` (jsonb) and records its run in `flexi_raw.sync_state`.
4. Only if **all four** succeeded: `REFRESH MATERIALIZED VIEW` for the four `v_*` views.
5. If any entity failed, the job throws so Hangfire records the run as Failed.

Health lives in `flexi_raw.sync_state` (one row per entity: `watermark`, `last_run_status`
= `RUNNING|OK|FAILED|CANCELLED|BACKFILL`, start/finish times, rows fetched/upserted,
`last_error_message` truncated to 2000 chars).

## Logic & formulas
**Ledger row mapping** (`LedgerSyncService.Map`):
- Key `flexi_id` = `idUcetniDenik` (SDK `JournalId`), never `id` — `ucetni-denik` is a view and
  returns `id = -1` for every row. A row without a parsable id fails the batch.
- `account_debit` / `account_credit` / `cost_center` / `currency` = `.FirstOrDefault()?.Code`
  of the nested `mdUcet` / `dalUcet` / `stredisko` / `mena` arrays.
- `amount` = `AmountLocal` (local currency, CZK), `numeric(18,4)`; one row carries both the
  debit and the credit account.
- `entry_date` = accounting date; `period` = `postingPeriod` (e.g. "2026/06", may differ from the
  entry month); `document_type` = `idDokl@evidencePath` (faktura-prijata, banka, interni-doklad,
  skladovy-pohyb, pokladni-pohyb); `contact` = `firma@showAs` ("CODE: Name"), else `nazFirmy`.
- `last_modified` = FlexiBee `lastUpdate` (Prague local time) converted to UTC with
  `TimeZoneInfo.Local`, i.e. it assumes the container runs on Prague time; on a UTC host it
  would be off by 1–2 h. Same conversion in the department, template and contact syncs.

**Watermark (ledger only)**: on success = time the run finished (UTC). On failure or
cancellation = the highest `last_modified` actually written, never moved backwards — sound
because pages arrive ordered by `lastUpdate`; the −1 h overlap on the next run re-reads any
tie group split across a page boundary, and upserts are idempotent. Department writes a
watermark it never reads; accounting templates and contacts are full refreshes with no watermark.

**Backfill** (`ILedgerBackfillService.BackfillAsync`, tool only): walks accounting-date calendar
months, pausing `BackfillThrottleMilliseconds` between pages. Stamps the watermark (to the
backfill **start** time) only if the range reaches today; 0 rows over the whole range is treated
as a failed query, not an empty period.

**Month reconciliation** (`LedgerReconciliationService`, issue #4770). The incremental sync only
upserts rows whose `lastUpdate` moved, so two things drift: (1) when an accountant edits a posted
document FlexiBee **re-posts** it — the old journal lines are deleted and new ones get **new
`idUcetniDenik`** — and the old rows stay in `ledger_entry` (counted twice; fully deleted documents
stay too); (2) lines with an **empty `lastUpdate`** (asset depreciation, `idDokl@evidencePath = majetek`,
account 551) never match `lastUpdate gte …`, so they are never synced after the initial backfill.
Per month (`datUcto` within the month), `ReconcileMonthAsync`:
1. `LedgerFlexiIdReader` lists FlexiBee's `idUcetniDenik` values (raw HTTP:
   `ucetni-denik/(datUcto between '…' '…').json?detail=custom:idUcetniDenik&add-row-count=true&limit=5000&start=…` — the filter is in the URL path; the `?filter=` query form is ignored on the staging company file,
   3–6 calls/month) and `@rowCount`. It throws on any HTTP/parse failure — the SDK would return an
   empty list instead. Filtering by an `idUcetniDenik` value does not work (IDs exceed int32).
2. Loads the local `flexi_id` set for `entry_date` in the month and diffs the sets (`LedgerMonthDiff`).
3. Equal → `OK`. Otherwise re-reads the month through `ILedgerClient.GetAsync` (as `BackfillAsync` does
   for one window; only rows FlexiBee listed are kept), then in **one transaction** upserts them, deletes
   the local rows FlexiBee lacks and checks the month's local ID set now equals FlexiBee's (else rollback,
   `FAILED`) → `REPAIRED`.
4. Writes one row to `flexi_raw.ledger_month_check` (`month` PK = first day, `checked_at`, `status`
   `OK|REPAIRED|FAILED|FAILED_GUARD`, `flexi_rows`, `local_rows_before/after`, `rows_deleted`,
   `rows_inserted`, `error_message` ≤ 2000 chars). FinancialOverview (#4771) reads the latest check per completed month: a month with no check, a
   `FAILED`/`FAILED_GUARD` check or a check older than `FinancialAnalysisOptions:TrustedCheckMaxAgeDays` (default 8) is read live from
   FlexiBee, so a stopped reconcile job slows the page (see "Trusted month" in `calc-financial-overview`). `sync_state.watermark` is not touched.

Guards — nothing is deleted or changed and the status is recorded when: the ID read fails, the ID list is
empty/shorter/longer than `@rowCount` or has duplicates (`FAILED`); FlexiBee reports 0 rows but local has
rows, the rows to delete exceed `MaxDeleteShare` (10 %) of the month's local rows, or FlexiBee's `@rowCount`
is implausible — above `MaxMonthRows` (200 000) or, for a month with at least `RatioGuardMinLocalRows` (1000)
local rows, above `MaxFlexiToLocalRatio` (5) times the local count; checked after the first ID page, the rest
is not read (`FAILED_GUARD`, needs a human); the re-read does not return every missing row (`FAILED`). A row whose accounting date moved to
another month is deleted/updated when the old/new month is reconciled; both are inside the weekly full pass.
After any `REPAIRED` month the four materialized views are refreshed (once per run). The job throws if any
month ended `FAILED*` or on the hard `RequestTimeoutSeconds` stop, so Hangfire shows it Failed; a spent `RunBudgetSeconds` or the `MaxMonthsPerRun` cap only defers the remaining months (the run still succeeds, the deferred count is logged); another writer holding the lock is
only a warning (the next run retries).

**Concurrency**: every writer of `ledger_entry` (`SyncAsync`, `BackfillAsync`, the reconcile) takes the same
PostgreSQL session advisory lock on the analytics connection. The sync/backfill wait for it (cancellable);
the reconcile does not wait: it skips with a `FlexiLedger.ReconcileSkipped` warning and returns `null`.

**Read views** (`Sql/flexi_raw_read_views.sql`, applied by hand):
- `v_posting` (not granted) splits each row into an MD side (+amount) and a DAL side (−amount)
  and flags `is_payroll`: accounts 52x, 331, 333, 335, 336, 342 and `548003`.
- Cost views keep accounts matching `^5[0-6]` (classes 50–56) and drop payroll rows.
  `v_cost_monthly_total` is therefore *operating cost excluding personnel*, not total cost.
- `v_marketing_spend_monthly`: accounts 518030–518036, 518004, 501002, 501004 by month,
  account, category, cost centre and supplier.
- `v_ad_spend_monthly`: channel by contact label prefix — `META: ` / `Meta Platform…` → meta,
  `GOOGLE: ` / `Google Ireland…` → google, `SEZNAMCZ: ` / `Seznam.cz,…` → sklik; accounts `^5[0-6]`.
- `v_payroll_monthly` exists and is granted to no role.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `AnalyticsDatabase:ConnectionString` | `""` (appsettings.json, Staging); absent in Production.json | Empty = whole sync unregistered. Real value comes from Key Vault `AnalyticsDatabase--ConnectionString` |
| `AnalyticsDatabase:MaxPoolSize` | 10 | Separate Npgsql pool for the analytics context |
| `FlexiAnalyticsSync:Enabled` | true | Job skips itself when false; also the job's default enabled flag |
| `FlexiAnalyticsSync:CronExpression` | `0 3 * * *` | Seed cron (see quirks: admin value wins after first seed) |
| `FlexiAnalyticsSync:TimeZone` | Europe/Prague | Cron time zone |
| `FlexiAnalyticsSync:BatchSize` | 500 | FlexiBee page size and upsert batch |
| `FlexiAnalyticsSync:InitialBackfillFrom` | 2020-01-01 | Ledger start when no watermark exists |
| `FlexiAnalyticsSync:RequestTimeoutSeconds` | 120 | Timeout for the entire nightly run |
| `FlexiAnalyticsSync:BackfillThrottleMilliseconds` | 250 (class default) | Pause between backfill pages |
| `FlexiLedgerReconcile:Enabled` | true | Reconcile job skips itself when false; also its default enabled flag |
| `FlexiLedgerReconcile:CronExpression` | `30 3 * * *` | Seed cron, after the nightly sync (admin value wins after first seed) |
| `FlexiLedgerReconcile:TimeZone` | Europe/Prague | Cron time zone, also decides the "Sunday" of the full pass |
| `FlexiLedgerReconcile:MonthsBack` | 3 | Nightly run: current month + this many previous months |
| `FlexiLedgerReconcile:FullPassDay` | Sunday | Weekday on which every month from `FlexiAnalyticsSync:InitialBackfillFrom` is reconciled |
| `FlexiLedgerReconcile:MaxDeleteShare` | 0.10 | Largest share of a month's local rows one run may delete; above it `FAILED_GUARD` |
| `FlexiLedgerReconcile:IdPageSize` | 5000 | Rows per `idUcetniDenik` listing page |
| `FlexiLedgerReconcile:RequestTimeoutSeconds` | 1200 | Hard stop of the whole reconcile run (own, not the sync's 120 s); backstop for the two limits below |
| `FlexiLedgerReconcile:RunBudgetSeconds` | 600 | No new month is started after this; the rest waits for the next run (at least one month is always done) |
| `FlexiLedgerReconcile:MaxMonthsPerRun` | 12 | Most months per run (0 = unlimited) |
| `FlexiLedgerReconcile:MaxMonthRows` | 200000 | Absolute cap on FlexiBee's `@rowCount` of a month; above it `FAILED_GUARD` after the first page |
| `FlexiLedgerReconcile:MaxFlexiToLocalRatio` | 5.0 | Cap as a multiple of the local row count (0 = off); applies from `RatioGuardMinLocalRows` |
| `FlexiLedgerReconcile:RatioGuardMinLocalRows` | 1000 | Local row count from which the ratio cap applies |
| `FlexiLedgerReconcile:ThrottleMilliseconds` | 250 | Pause between FlexiBee page calls |

## Runtime facts
- **Reconcile logging (#4770).** One line per month: `FlexiLedger.ReconcileMonth month=… status=… flexiRows=… deleted=… inserted=… elapsedMs=…`
  — Information for `OK`, Warning for `REPAIRED`, Error for `FAILED` / `FAILED_GUARD` (with `reason=`).
  `FlexiLedger.ReconcileSkipped` (warning) means the lock was busy.
- **Drift found 2026-12-21 (production, read-only, #4770):** Sep–Nov 2026 held 141 / 351 / 279 rows FlexiBee no longer
  has (issued invoices 556, stock movements 105, received invoices 76, bank 28, internal 6 over the three months),
  and Oct/Nov missed 4 / 9 FlexiBee rows (depreciation, 5 stock movements). Months before the first live run
  (2026-09-24) matched exactly. Effect: revenue +1–2 %, costs up to +2.5 % per month.
- **Attributing slow `ucetni-denik` calls (#4725).** Each page `LedgerSyncService` fetches is logged as `FlexiLedger.SyncQueryCompleted mode=incremental|backfill` with `limit`, `skip`, `rows` and `elapsedMs`; Heblo's own live ledger reads (FinancialOverview, margins) log `FlexiLedger.QueryCompleted` / `QueryFailed` instead (see calc-financial-overview).
- Live in production since 2026-09-24: `sync_state` shows all four entities OK; first nightly
  delta was 1 637 ledger rows — agent memory `project_flexi_raw_reporting_schema` — 2026-09-24.
- `flexi_raw.ledger_entry` held 673 898 rows, 2020-01-01..2026-09-30, 1 146 MB (mostly
  `raw_payload`), reconciled exactly with FlexiBee; loaded in 63 min by the backfill tool —
  same memory + `docs/architecture/metabase.md` — 2026-09-22.
- Cost centres present: BUVOL, C, MARKETING, PRODEJNA, SKLAD, VYROBA — same memory — 2026-09-24.
- Staging `Heblo_TST` holds the schema, dimensions and one rehearsal month only, with its
  watermark set — `docs/architecture/metabase.md` — 2026-09-22.
- `metabase_ro`'s SELECT on the matviews is visible only via `has_table_privilege`;
  `information_schema.role_table_grants` omits materialized views — agent memory — 2026-09-24.
- As plain views each Metabase card took 18.6 s; as matviews ~36 ms —
  `docs/architecture/metabase.md` — 2026-09-22.

## Known quirks
- **Before #4770 the table drifted from FlexiBee** (see Month reconciliation): deleted/re-posted lines were never removed and
  `lastUpdate`-less lines (depreciation) never arrived. Production months Aug–Nov 2026 are repaired by the first weekly
  full pass, or on demand by `--reconcile 2026-08-01 <today>`. The cause of 5 `skladovy-pohyb` lines missed by the
  incremental run is not proven (suspected `skip` paging over a changing result set); the reconcile repairs it either way.
- **`ledger_month_check` and the migration are manual** like every analytics migration
  (`dotnet ef database update --context AnalyticsDbContext`, migration `AddLedgerMonthCheck`) — apply it **before**
  the deployed job's first run, otherwise every month fails on the missing table. `metabase_ro` has no grant on it.
- **Hangfire status used to lie.** Entity failures are counted, not thrown, so until #4301 a
  run with 4 failed entities showed Succeeded. The job now throws when `FailedServices > 0`.
  `sync_state` remains the per-entity source of truth.
- **One bad ledger page used to fail all four entities** (first live run, 2026-09-24: 1 260 of
  1 637 rows lost, `sync_state` stuck on RUNNING for six hours). Cause: skip paging over
  `order=lastUpdate` with no tiebreaker returned a row twice → "already being tracked" → the
  orphaned INSERTs were flushed by the FAILED bookkeeping and by every later entity on the
  shared context. Fixed in #4299: de-dup by key per batch, `ChangeTracker.Clear()` after every
  batch, before terminal bookkeeping, and between entities.
- **The dimension syncs do not clear the tracker before writing FAILED** (only the ledger does).
  A failed `SaveChanges` inside department/template/contact can still leave that entity's
  `sync_state` on RUNNING; the orchestrator counts it failed either way. (Read from code, not
  observed.)
- **The 120 s timeout covers the whole run.** A large ledger delta is cancelled, recorded
  CANCELLED with its high-water mark kept, the remaining entities do not run, views are not
  refreshed, and Hangfire records Failed; the next night continues from the mark.
- **The order-by-`lastUpdate` guarantee is real** (`LedgerRequest(DateTime since)` sets
  `Order = "lastUpdate"`, pinned by `LedgerRequestOrderingTests`). It was wrongly reverted once
  (69512771e) on the claim the SDK sends no order; don't repeat that.
- **288k ledger rows share `lastUpdate` = 2025-06-03** (FlexiBee bulk touch) — the reason
  duplicates across pages happen at all.
- **`accounting_template` on ledger rows is always NULL**: `ucetni-denik` has no předkontace
  property. Marketing is grouped by account instead; backlog #38–#43 by template cannot be served.
- **`contact.cin` / `contact.vatin` are always NULL**: the SDK's `ContactListRequest` never
  requests `ic`/`dic`. Anything keyed on supplier VAT id must match the contact label.
- **An empty contact type list is not "no filter"**: it renders `typVztahuK in ()`, FlexiBee
  rejects it, and the client logs and returns an empty list. Hence all four types are passed and
  an empty result throws.
- **Class 5 is not all operating cost**: group 58 is a contra-cost (−3 334 877.67 Kč on the
  2020–2026 load) and 59 is income tax (+1 847 600.00 Kč), so views bound to `^5[0-6]`.
- **`548003` leaks payroll**: statutory liability insurance is 4.2 ‰ of the wage base, so it is
  in the payroll predicate even though it is not 52x.
- **PRODEJNA carries costs only**; all shop revenue is booked to cost centre C, so shop revenue
  (#36) cannot come from this data.
- **Admin cron/enable wins after first seed**: `RecurringJobSeeder` preserves the stored
  `CronExpression`/`IsEnabled` in `RecurringJobConfigurations`, so changing
  `FlexiAnalyticsSync:CronExpression` later does not move an already-seeded job.
- **The stack was dormant May–Sept 2026**: written in May against a separate `anela_analytics`
  database that was never created; ADR-007 (2026-09-22) moved it into `Heblo_V3.flexi_raw`.
  `docs/superpowers/plans/2026-05-20-flexi-analytics-sync.md` describes the superseded design.
- **Migrations and view SQL are manual** (`dotnet ef database update --context AnalyticsDbContext`,
  `psql -f …/flexi_raw_read_views.sql`); a new view needs both the SQL and, if Metabase should
  see it, a line in `ReadModels` so it gets refreshed.

## Code entry points
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/FlexiAnalyticsSyncJob.cs` — job metadata, timeout, failure → Hangfire
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/FlexiAnalyticsSyncService.cs` — entity loop, tracker clearing, matview refresh
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerSyncService.cs` — incremental + backfill, watermark rules, row mapping
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/FlexiLedgerReconcileJob.cs` — reconcile job, month selection, view refresh, failure → Hangfire
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerReconciliationService.cs` — per-month repair, transaction, status row
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerMonthDiff.cs` — set diff and every guard (pure)
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerFlexiIdReader.cs` — raw `idUcetniDenik` + `@rowCount` listing
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerAdvisoryLock.cs` — mutual exclusion of ledger writers
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/FlexiLedgerReconcileOptions.cs` — reconcile config defaults
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/ContactSyncService.cs` — contact full refresh, empty-result guard
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/DepartmentSyncService.cs` — cost centres
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/AccountingTemplateSyncService.cs` — předkontace
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/FlexiAnalyticsSyncOptions.cs` — config defaults
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/FlexiAdapterServiceCollectionExtensions.cs` — connection-string-gated registration
- `backend/src/Anela.Heblo.Persistence.Analytics/AnalyticsDbContext.cs` — tables, columns, schema pin
- `backend/src/Anela.Heblo.Persistence.Analytics/AnalyticsPersistenceModule.cs` — own data source and resilience pipeline (statement timeouts are not retried; connection errors still are)
- `backend/src/Anela.Heblo.Persistence.Analytics/Sql/flexi_raw_read_views.sql` — views, payroll predicate, grants
- `backend/tools/Anela.Heblo.FlexiAnalyticsBackfill/Program.cs` — backfill / `--incremental` / `--reconcile` runner
- `docs/architecture/metabase.md` — operations, grant model, cut-over notes
