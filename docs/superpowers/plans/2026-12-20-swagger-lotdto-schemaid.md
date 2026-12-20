# Fix Swagger swagger.json 500: duplicate LotDto schemaId (#4749)

**Goal:** `GET /swagger/v1/swagger.json` returns 200; both lot DTOs are distinct schemas.

**Decision:** Option 1 from the issue. Rename `Catalog.Inventory.Contracts.LotDto` to `InventoryLotDto`.
No other same-named DTO collisions: the new test generates the whole document and would fail on any.
The catalog `LotDto` keeps its name. In the NSwag client the inventory type was already emitted as `LotDto2`
(not used outside `api-client.ts`), so it becomes `InventoryLotDto`; no frontend code changes.

## Steps
1. Add `SwaggerDocumentTests` (`ISwaggerProvider.GetSwagger("v1")`), assert `/api/lots` and both schemas exist. Verify it fails (red).
2. Rename the class/file and its usages (4 response classes, `CreateLotHandler.MapToDto`).
3. Update `frontend/src/api/generated/api-client.ts`: `LotDto2` -> `InventoryLotDto`, `ILotDto2` -> `IInventoryLotDto` (rename only; no unrelated regeneration drift).
4. Verify: backend build, `dotnet format`, Lot + Swagger tests, frontend `tsc` for `src`.
