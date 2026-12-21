# BatchPlanningService: typed error responses instead of ArgumentException (#4459)

1. Add `ErrorCodes.SemiproductNotFound = 1219` (404) and `ErrorCodes.NoProductsForSemiproduct = 1220` (400) in the Manufacture 12XX block. `ProductNotFound` (404) is reused for the single-phase unknown product.
2. Replace the three `throw new ArgumentException` sites in `BatchPlanningService` with `new CalculateBatchPlanResponse(code, {ProductCode})`.
3. `ManufactureBatchController.HandleResponse` already maps error codes to HTTP status via `[HttpStatusCode]`, so 404/400 follow with no controller change; the MCP tool already converts `!Success` to `McpException` with the code.
4. Update `BatchPlanningServiceTests` to assert error responses; add a single-phase product-not-found test.

Decision: two new distinct codes (semiproduct missing is 404, "no product uses it" is 400 since it is a precondition failure of the request).
