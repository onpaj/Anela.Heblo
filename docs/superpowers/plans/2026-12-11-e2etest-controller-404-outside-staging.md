# E2ETest controller: 404 outside Staging/Development (issue #4659)

**Goal:** `/api/E2ETest/*` must return a plain 404 in Production instead of a 500 from DI activation failure.

**Decisions (unattended run):**
- Remove `E2ETestController` from the MVC application model via an `IApplicationModelConvention`
  (`E2ETestControllerConvention`) whenever `E2ETestAuthenticationMiddleware.ShouldBeRegistered` is false.
  Registered through `MvcOptions` configured from the built container, so the final config/environment decide
  (WebApplicationFactory overrides included).
- Removing the routes alone yields 405 for unmatched POSTs (SPA fallback guard) and 503 for unmatched GETs when
  `index.html` is missing. Added one rule to `ConfigureSpaFallback`: an unmatched `/api/*` request returns 404 for every method.
- Test via the `Test` environment (UseMockAuth=true), which fails the same gate as Production; booting the app
  as Production in tests would need the full production config. Convention unit test covers Production explicitly.
- Side observation (anonymous `/api/weather-forecast`) is out of scope.

**Tasks**
1. Convention + registration in `Program.cs` → check: integration test POST `/api/E2ETest/auth` → 404.
2. Unmatched `/api/*` → 404 in `ConfigureSpaFallback` → check: POST `/api/does-not-exist` → 404; `SpaFallbackTests` still pass.
3. `dotnet build`, `dotnet format`, run `E2ETestController*` and `SpaFallbackTests` tests.
