# FlexiBee stock-to-date failure surfaces as HttpRequestException (#4805)

**Problem:** When FlexiBee answers `stav-skladu-k-datu/query` with HTTP 500, Rem.FlexiBeeSDK 0.1.144 hands back no data (null) / throws `ArgumentNullException("source")`. `CatalogResilienceService` only retries `HttpRequestException`/timeouts, so `RefreshErpStockData` fails without retry and logs a misleading cause.

**Decision:** The SDK is consumed as NuGet 0.1.144 and hides the real status code, so a fix in another repo would widen scope. Translate in `FlexiStockClient` (both `ListByWarehouse` and `StockToDateAsync`): null result or `ArgumentNullException("source")` -> `HttpRequestException` (status 500, inner exception kept, error logged). Null is NOT turned into an empty list, so cached ERP stock is never overwritten with nothing.

**Steps / checks**
1. Adapter tests: null result and `ArgumentNullException` -> `HttpRequestException` (500) for `ListAsync` and `StockToDateAsync`.
2. Refresh test: ERP `HttpRequestException(500)` -> `RefreshErpStockData` throws, cached stock unchanged.
3. `dotnet build`, `dotnet format`, relevant tests.
