# LedgerService cache-hit + GetCosts coverage (issue #3938)

**Goal:** Cover the `LedgerService.GetLedgerItems` cache-hit early return and the `GetCosts` per-day/department aggregation (plus the `GetPersonalCosts` / `GetDirectCosts` prefix wiring). Tests only — no behaviour change.

**Decision (unattended run):** Per the grooming comment, the two `OperationCanceledException` branches are already covered by `LedgerServiceTests` (`GetLedgerItems_WhenInternalTimeoutCancels_LogsWarningAndRethrows`, `GetLedgerItems_WhenCallerCancels_LogsInformationAndRethrows`), so they are not duplicated. Scope is the cache-hit path and `GetCosts` only.

## Task 1 — `backend/test/Anela.Heblo.Adapters.Flexi.Tests/Accounting/LedgerServiceCacheAndCostsTests.cs`
Real `MemoryCache`, mocked `ILedgerClient` + `IMapper`.
- Pre-populated cache entry for the computed key → returned instance, client never called
- Two sequential identical calls → client called once, same instance returned
- Same range but different department → separate cache key, client called again
- `GetCosts` with mixed dates/times/departments → one row per (day, department), amounts summed, ordered by date
- `GetPersonalCosts` → debit prefixes `["52"]`; `GetDirectCosts` → `["51","52"]`; department forwarded

**Check:** `dotnet test backend/test/Anela.Heblo.Adapters.Flexi.Tests --filter "FullyQualifiedName~LedgerService"` → all green; `dotnet format --verify-no-changes` clean.
