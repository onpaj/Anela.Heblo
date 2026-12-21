# PackingMaterials daily consumption: date validation via FluentValidation

Issue: onpaj/Anela.Heblo#4484

## Goal
Move date validation out of `PackingMaterialsController.GetDailyConsumptionBreakdown` into FluentValidation, matching the `GetConsumptionHistory` pattern.

## Steps
1. `GetDailyConsumptionBreakdownRequest.Date` becomes `string?`.
2. Add `GetDailyConsumptionBreakdownRequestValidator` (`yyyy-MM-dd`, missing/empty/malformed is invalid). `ValidationBehavior` throws `ValidationException`, which the global exception handling maps to HTTP 400 as for the sibling endpoint.
3. Register the validator and `ValidationBehavior` for this request in `PackingMaterialsModule` (per-request registration, same as `GetConsumptionHistoryRequest`; no global behavior exists, so there is no duplicate).
4. Handler parses the date with `DateOnly.TryParseExact`; the controller only forwards the string.
5. Tests: validator (valid, invalid, empty/null/whitespace), handler tests use a string date, plus a handler test for an unparsable date.

## Decision
The handler returns `Success = false` with an error for an unparsable date. This is a defensive path only; the validator rejects it first on the HTTP pipeline.
