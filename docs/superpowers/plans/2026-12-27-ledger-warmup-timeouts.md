# FinancialOverview warm-up: stop piling queries on ledger_entry (#4835)

Findings: `ix_ledger_entry_entry_date` already exists (AnalyticsDbContext), and `GetDailyTotalsAsync` filters on `EntryDate`, so the query can use it; no migration. Production EXPLAIN is a separate IT-InfraAdmin task. The ~30 queries came from `RefreshFinancialDataAsync` calling `GetMonthTotalsAsync` once per month, each with its own range read, check query and watermark query, and each retried 3x at 10 s by the analytics Polly pipeline.

1. `RefreshFinancialDataAsync`: read totals for all months once (`GetMonthTotalsAsync` with the whole range), then stock changes per month. Check: new service test asserts one `GetDailyTotalsAsync`, identical cached values.
2. `DbResilienceOptions.RetryOnTimeout` (default true), off for the analytics pipeline; `TransientErrorClassifier.IsTimeout`. Check: pipeline/classifier tests.
3. Gap warning: reason `synced ledger read timed out` / `failed (<type>)`. Check: service tests on the logged warning.
4. Update `docs/processes/calc-financial-overview.md`.
