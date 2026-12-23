# GridLayouts: require authorization (#4722)

Goal: anonymous GET/PUT/DELETE on `api/GridLayouts/{gridKey}` return 401 instead of 500.

1. Add `[Authorize]` (plain, same as `DiagnosticsController`) at class level of `GridLayoutsController` — covers Get, Save, Reset. Handlers untouched; no global fallback policy.
2. Test `GridLayoutsControllerAuthorizationTests`: reflection guard (class has `[Authorize]`, no `[AllowAnonymous]` on actions) plus an authenticated HTTP call that must not be 401/403. The test host uses mock auth (every request authenticated), so a true anonymous HTTP call is not possible there; decision recorded in the PR.
3. Validation: `dotnet build`, `dotnet format --verify-no-changes`, filtered `dotnet test`.
