# SubmitManufactureHandler: use ManufactureOrder.ApplyErpDocuments

Issue: onpaj/Anela.Heblo#4791 (depends on #4774 / PR #4790, merged).

## Goal
Remove the duplicated "non-null code is stored with the stamp time; null leaves code and date untouched" rule from `SubmitManufactureHandler.PersistDocCodesAsync`.

## Steps
1. Test first: add `PersistDocCodes_WhenOnlyDirectSemiProductOutputCodeSet_...` to `SubmitManufactureHandlerTests` (only `DirectSemiProductOutputDocCode` set, order already has all five `Doc*` pairs; expect discard-residue stamped with `now`, `Doc*` untouched). Existing tests stay unmodified.
2. In `PersistDocCodesAsync` replace the five inline `Doc*` blocks with one `order.ApplyErpDocuments(stampedAtUtc: now, doc...: ...)` using named arguments; do not pass `erpOrderNumber*`.
3. Keep the `DirectSemiProductOutputDocCode` -> `ErpDiscardResidueDocumentNumber(+Date)` block inline, with the same `now`.
4. Verify: `dotnet build`, `dotnet format --verify-no-changes`, full backend tests.

## Out of scope
Extending `ApplyErpDocuments`, any other caller or behaviour change.
