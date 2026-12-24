# GridLayouts: require authorization (#4722)

Goal: anonymous GET/PUT/DELETE on `api/GridLayouts/{gridKey}` return 401 instead of 500.

1. Add `[Authorize]` (plain, same as `DiagnosticsController`) at class level of `GridLayoutsController` — covers Get, Save, Reset. Handlers untouched; no global fallback policy.
2. Test: reflection guard in the existing `Authorization/GridLayoutsControllerAuthorizationTests` (class has `[Authorize]`, no action has `[AllowAnonymous]`). The test host uses mock auth (every request is authenticated), so neither an anonymous 401 nor an authenticated-vs-403 case can be tested over HTTP there; the attribute check is the guard. No HTTP test is added.
3. Validation: `dotnet build`, `dotnet format --verify-no-changes`, filtered `dotnet test`.
