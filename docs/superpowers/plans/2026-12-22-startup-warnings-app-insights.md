# DI-time "not configured" warnings to Application Insights (#4795)

**Goal:** warnings raised while services are registered (no `ILogger` yet) also reach Application Insights.

**Design (decisions):**
- `IStartupWarnings` / `StartupWarningCollector` + `AddStartupWarning(services, source, message)` and `IServiceProvider.LogStartupWarnings()` live in `Anela.Heblo.Xcc/Telemetry` (Xcc is referenced by Application, the adapters and the API).
- `AddStartupWarning` still writes `[source] message` to `Console.Error` (unchanged output), and records the pair in one collector instance stored in the `IServiceCollection` as a singleton, so repeated calls share it. Duplicate (source, message) pairs are kept once.
- `Program.cs` calls `app.Services.LogStartupWarnings()` right after `builder.Build()`: one `Warning` per entry, category `Anela.Heblo.Startup`, template `Startup configuration warning [{Source}] {Message}`.
- Migrated call sites on `main`: `MarketingAdsModule` (`MarketingAds`), `GoogleAdsMarketingAdsServiceCollectionExtensions` (`GoogleAds`), `ShoptetOrdersAnalyticsServiceCollectionExtensions` (`ShoptetOrdersSync`).
- Not in this PR: the MetaAds/GoogleAds adapter extensions from #4784 (still open); they migrate by calling `services.AddStartupWarning(...)`.

**Steps:**
1. Failing tests for the collector (add, dedupe), flush to `ILogger` (level, category, `Source`/`Message` properties, nothing when empty), `Console.Error` format, GoogleAds call site.
2. Implement `StartupWarnings.cs`.
3. Migrate the three call sites; hook `Program.cs`.
4. Update `docs/processes/sync-shoptet-orders.md`.
5. `dotnet build`, `dotnet format`, run the new tests.
