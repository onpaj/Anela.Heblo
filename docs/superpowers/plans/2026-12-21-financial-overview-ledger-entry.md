# FinancialOverview: read completed months from `ledger_entry` (#4768)

Goal: the FinancialOverview real-time path (default view, because the Buvol exclusion bypasses the cache) no longer
queries FlexiBee `ucetni-denik` over up to 30 months. Completed months are aggregated from the synced table
`flexi_raw.ledger_entry`; FlexiBee stays only for the current/partial month and sync gaps. Follow-up to #4725 / PR #4766.

Decisions (recorded here because the issue left them open):
- **Layering.** `Application` does not reference `Persistence.Analytics`. New domain port `ILedgerMonthlyTotalsReader`
  (Domain/Accounting/Ledger); implementation `LedgerMonthlyTotalsReader` in `Adapters.Flexi/Analytics`, registered next to the
  sync services, i.e. only when `AnalyticsDatabase:ConnectionString` is set. `FinancialAnalysisService` takes it as an
  optional constructor argument (null = always live, previous behaviour).
- **Aggregation grain.** SQL `GROUP BY entry_date, cost_center` with conditional sums for debit5/credit5/debit6/credit6 and a
  row count; months are bucketed in memory. Avoids relying on provider translation of `DateOnly.Year/Month`, and keeps the
  department exclusion in C# with exactly the live predicate (null cost centre never excluded, case-insensitive).
- **Sync gap.** A completed month counts as synced only if `ledger_entry` has a row for it and the ledger sync watermark (`flexi_raw.sync_state`, via `GetSyncedUpToAsync`) is at or after the start of the next month; otherwise -> read live (one
  query pair per run of consecutive gap months) and log a warning. A reader exception also falls back to live.
- **Scope of "completed".** Months before the current UTC month (same boundary the service already uses). Applies to the
  overview real-time path, comparison full-month cells and the cache warm-up (`RefreshMonthlyDataAsync`), all inside
  `FinancialAnalysisService`. Partial comparison cell and the current month stay live. No change to margins, cost pools, `LedgerService`, sync.
- **Staleness.** Completed months may lag by up to one night; documented in `calc-financial-overview`, `module-financial-overview`, `sync-flexi-analytics`.

Steps (each with a verifiable check):
1. Domain port + EF reader + DI. Check: builds.
2. `FinancialAnalysisService.GetMonthTotalsAsync` and use it in real-time, comparison cell, warm-up. Check: existing FinancialOverview tests still pass (46).
3. Tests (`Adapters.Flexi.Tests/Analytics`): reconciliation live vs `ledger_entry` on the same fixture (prefix 5/6, reversals, 5->5, department exclusion); known-value test; no live call for completed months; current month live; gap fallback + warning; empty table; reader throws; comparison; warm-up.
4. Docs + `check.py index`/`check`; `dotnet format`; build; relevant tests.
