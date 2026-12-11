# StockUpOperationRepository coverage (issue #4583)

**Goal:** Cover `StockUpOperationRepository.QueryAsync` state/date filtering and `GetActiveCountsAsync`, and pin the enum ↔ partial-index contract. Tests only — no behaviour change.

**Decision (unattended run):** The grooming comment flags the unrecognised-state fallback (no filter → all rows) as an open product decision. This change does **not** alter it; a test pins the current behaviour with a comment pointing at #4583, so a deliberate change later must update the test too.

**Limitation:** EF InMemory cannot verify the SQL `IN (0, 1, 3)` translation. Instead, the ordinals are pinned and the model's `IX_StockUpOperations_State_Active` filter string is asserted against the `(int)` enum values. Real-Postgres coverage of the summary path already exists in `GetStockUpOperationsSummaryIntegrationTests`.

## Task 1 — `backend/test/Anela.Heblo.Tests/Features/Catalog/Stock/StockUpOperationRepositoryTests.cs`
- "Active" alias (case-insensitive) → exactly Pending/Submitted/Failed
- Exact state names filter case-insensitively
- Unrecognised / empty state → no state filter (current behaviour)
- `CreatedTo` includes the whole day (time part ignored), excludes next midnight; `CreatedFrom` inclusive
- `GetActiveCountsAsync`: per-state counts, Completed ignored, SourceType filter, zeros when empty
- Enum ordinals pinned; partial index filter matches active ordinals

**Check:** `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~StockUpOperationRepositoryTests"` → all green.
