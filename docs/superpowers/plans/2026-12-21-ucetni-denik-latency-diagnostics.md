# ucetni-denik latency: diagnostics + analysis (#4725)

Goal: make slow FlexiBee `ucetni-denik/query` calls attributable from logs and document the callers.
Scope decision: no behaviour change. The real fix (FinancialOverview not hitting FlexiBee live) changes
data-freshness semantics, so it is written up as options in the PR description for the CTO.

1. `LedgerService`: add `outcome=` to `QueryCompleted`; log `QueryFailed` (timeout/error) with from/to/span/debit/credit/dept/elapsedMs. Test: failure logs filter + elapsed.
2. `LedgerSyncService`: log `SyncQueryCompleted` per incremental and backfill page (limit, skip, rows, elapsedMs).
3. Update process docs (calc-financial-overview, sync-flexi-analytics, calc-margins verified_at).
4. Verify: build + `dotnet test ... --filter Ledger` (55 pass).
