# Ads adapters: "not configured" warnings via the startup warning collector (#4799)

**Goal:** `AddMetaAdsAdapter` / `AddGoogleAdsAdapter` report "not configured" through `services.AddStartupWarning(...)` so it reaches Application Insights (category `Anela.Heblo.Startup`, `Source` property).

**Decision:** `AddStartupWarning` writes `[source] message` to `Console.Error`, so passing the original text as `message` keeps the console output byte-identical. Messages name settings keys only, no secret values.

## Tasks
1. Replace `Console.Error.WriteLine` in both extensions with `AddStartupWarning("MetaAds"|"GoogleAds", message)`.
2. Tests in `StartupWarningsTests`: each adapter with empty config records one warning with the right source and keeps the identical console line.
3. Validate: `dotnet build`, `dotnet format --verify-no-changes`, `dotnet test --filter StartupWarningsTests`.
