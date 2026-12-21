# Remove DqtRun.Results navigation property (#4327)

Goal: drop the unused-for-writes `DqtRun.Results` collection, which made `InvoiceDqtJobRunner` contain a misleading no-op, with no DB schema change.

## Decisions
- `DqtRun.Results` was also used as a carrier on the read path (`GetWithResultsAsync` -> `InvoiceDqtResultShaper`). Replacing it: new `IDqtRunRepository.GetInvoiceResultsAsync(runId, page, pageSize)` (same ordering/paging as before); `InvoiceDqtResultShaper` calls it, like `DriftDqtResultShaper` does with `GetDriftResultsAsync`. API response is unchanged. `GetWithResultsAsync` now returns only the run (name kept to stay in scope).
- Fully removing the `HasMany` would drop the FK `InvoiceDqtResults.DqtRunId -> DqtRuns.Id`. Instead the relationship is kept without a navigation: `HasMany<InvoiceDqtResult>().WithOne().HasForeignKey(DqtRunId).OnDelete(Cascade)`. The model snapshot only changes `WithMany("Results")` -> `WithMany()` and loses `b.Navigation("Results")`; no migration.

## Steps
1. Remove property from `DqtRun`; remove dead loop and comment in `InvoiceDqtJobRunner`.
2. Add `GetInvoiceResultsAsync`; update shaper and `GetWithResultsAsync`.
3. Update `DqtRunConfiguration` and the model snapshot.
4. Update tests (`InvoiceDqtJobRunnerTests`, `InvoiceDqtResultShaperTests`).
5. Verify: build, DataQuality tests, `dotnet ef migrations has-pending-model-changes` (no changes).
