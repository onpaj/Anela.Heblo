# Close anonymous controllers + authorization coverage test (#4811)

**Goal:** No controller action is reachable anonymously by accident.

## Steps
1. Add plain `[Authorize]` (default policy: authenticated + base role, as most of the API; changed from the `AuthenticatedUser` policy after Thufir review, because that policy admits users without the base role) to `InvoicesController`,
   `DashboardController`, `GridLayoutsController`, `WeatherForecastController`. Authenticated-user level only, no `[FeatureAuthorize]`.
2. Mark `ConfigurationController` with an explicit `[AllowAnonymous]` (anonymous by design; the frontend reads it before login).
3. Add `ControllerAuthorizationPresenceTests`: reflection over all controllers; every routed action must be covered by an
   `IAuthorizeData` or `IAllowAnonymous` attribute on the action or controller (inherited included). A second theory pins
   the four fixed controllers to the default policy.
4. Validate: `dotnet build`, `dotnet format`, authorization tests.

## Decisions
- No other unattributed controllers were found by the coverage test.
- #4722 (GridLayouts returning 500 instead of 401) is addressed by step 1: the request is now rejected by the auth middleware.
