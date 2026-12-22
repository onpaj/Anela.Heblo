# Read a completed month live when its ledger reconciliation is missing, failed or stale (issue #4771)

> Executed with TDD. Spec: GitHub issue #4771 (acceptance criteria 1-6). Builds on #4768 (`ledger_entry` read path) and #4770 (`flexi_raw.ledger_month_check`).

**Out of scope:** sync/reconcile, current-month live path, cache semantics.

## Decisions
1. `ILedgerMonthlyTotalsReader` gets `GetMonthChecksAsync(from, to)` returning `LedgerMonthCheckResult` (month, status, checked_at). The table has one row per month, so that row is the latest check. Months never checked are simply absent.
2. `FinancialAnalysisOptions.TrustedCheckMaxAgeDays` (default 8). Trusted = status `OK`/`REPAIRED` and `now - checked_at <= max age`.
3. Untrusted completed months are skipped when building the `ledger_entry` result, so the existing live fallback reads them. The existing "gaps" warning (one per overview request; the comparison and the cache warm-up call it per month, so they log one per month read) now lists each month with its reason; the zero-row/watermark rules remain additional triggers.
4. If the check read throws, log a warning and apply the zero-row/watermark rules only (#4768 behaviour). It is a separate try/catch so it never fails the page nor discards the row read.
5. The check query runs only when completed months are requested and the reader is registered (analytics DB configured).

## Tasks
1. Domain interface + EF reader (`LedgerMonthChecks`).
2. Service: `CollectUntrustedMonthsAsync`, skip untrusted months, reasons in the warning.
3. Tests (`FinancialOverviewLedgerEntryTests`): OK, REPAIRED, FAILED, FAILED_GUARD, no row, stale, just-inside age, mixed months with a single warning, zero-row with OK check, check table unavailable, comparison path. Existing fixtures get fresh OK checks by default.
4. Docs: `calc-financial-overview.md` (Sync gap fallback, Known quirks), `module-financial-overview.md`.
