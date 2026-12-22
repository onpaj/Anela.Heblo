# calculate-batch-plan: typed error for products without manufacture template (#4793)

**Problem:** `CalculateBatchPlanHandler.Handle` dereferences the result of `GetManufactureTemplateAsync` without a null check, so a Product without a template causes a `NullReferenceException` (HTTP 500).

**Plan**
1. Add a failing unit test in `CalculateBatchPlanHandlerTests`: null template -> `ErrorCodes.ManufactureTemplateNotFound`, param `ProductCode`, `IBatchPlanningService.CalculateBatchPlan` never called.
2. In the handler, return `new CalculateBatchPlanResponse(ErrorCodes.ManufactureTemplateNotFound, {ProductCode})` when the template is null (same as sibling handlers).
3. Frontend: `ManufactureTemplateNotFound` already has a Czech message in `frontend/src/i18n.ts` ("Výrobní šablona nebyla nalezena"); no change needed.
4. Run `dotnet build`, `dotnet format`, and the Manufacture tests.

Decision: no process doc change; behaviour for products with a template and semiproducts is untouched.
