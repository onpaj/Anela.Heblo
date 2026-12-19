# Fix E2E header auth (403) and `/api/E2ETest/auth-status` (400) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the staging E2E `X-E2E-Test-Token` header path authorize like the session-cookie path, and make `GET /api/E2ETest/auth-status` return 200 for an authenticated E2E session.

**Architecture:** Two independent, local fixes in the API project. (1) `E2ETestAuthenticationMiddleware` header branch runs the registered `IClaimsTransformation` (`PermissionClaimsTransformation`) on the synthetic principal before assigning `context.User`, exactly what `AuthenticateAsync` does for the cookie branch, so `super_user` expands into all AccessMatrix role claims. (2) `E2ETestController.GetAuthStatus` groups claims by type (`Dictionary<string, string[]>`) instead of `ToDictionary`, which threw on duplicate role claims.

**Tech Stack:** .NET 8, ASP.NET Core authentication, xUnit + Moq + FluentAssertions, Playwright (E2E spec un-skip).

**Source:** Paperclip ANE-46 (bug report from ANE-45 staging verification).

**Decisions (small gaps resolved from code):**
- Keep the header path (it is documented in `docs/integrations/marketing-agents-identity.md` and `docs/processes/flow-ad-proposal-approval.md` as a supported per-request alternative). Fix it instead of removing it.
- Resolve `IClaimsTransformation` with `GetRequiredService`. `AddAuthentication()` always registers one (Noop by default, `PermissionClaimsTransformation` in Heblo), so it is always present in the real app.
- `auth-status` keeps accepting only the `E2ETestCookies` scheme (unchanged attribute). The doc note clarifies it is a cookie-session endpoint.
- Response shape change: `user.claims` becomes `{ type: string[] }`. Nothing in the frontend or tests reads `user.claims` (only `authenticated`, `message`, `user.name`).

---

### Task 1: Header branch runs claims transformation

**Files:**
- Modify: `backend/src/Anela.Heblo.API/Infrastructure/Authentication/E2ETestAuthenticationMiddleware.cs`
- Test: `backend/test/Anela.Heblo.Tests/Infrastructure/Authentication/E2ETestAuthenticationMiddlewareTests.cs`

- [ ] **Step 1: Write failing test** `InvokeAsync_ValidToken_RunsClaimsTransformationOnSyntheticUser`: register a mock `IClaimsTransformation` that adds `ClaimTypes.Role = products.catalog.read`; assert `context.User.IsInRole("products.catalog.read")`. Update the existing FR-6 test to register a pass-through transformation.
- [ ] **Step 2: Run** `dotnet test --filter E2ETestAuthenticationMiddlewareTests` — expect the new test to FAIL.
- [ ] **Step 3: Implement**: after building `principal`, `principal = await context.RequestServices.GetRequiredService<IClaimsTransformation>().TransformAsync(principal);` then `context.User = principal;`.
- [ ] **Step 4: Run tests** — expect PASS.

### Task 2: `auth-status` groups duplicate claim types

**Files:**
- Modify: `backend/src/Anela.Heblo.API/Controllers/E2ETestController.cs`
- Create: `backend/test/Anela.Heblo.Tests/Controllers/E2ETestControllerAuthStatusTests.cs`

- [ ] **Step 1: Write failing test**: controller in `Staging` env with a user carrying two `ClaimTypes.Role` claims; assert `OkObjectResult` and that the `claims` dictionary maps the role type to both values.
- [ ] **Step 2: Run** — expect FAIL (`ArgumentException` from `ToDictionary`).
- [ ] **Step 3: Implement**: `User.Claims.GroupBy(c => c.Type).ToDictionary(g => g.Key, g => g.Select(c => c.Value).ToArray())`.
- [ ] **Step 4: Run tests** — expect PASS.

### Task 3: Un-skip E2E spec, update docs

**Files:**
- Modify: `frontend/test/e2e/core/staging-auth.spec.ts` (remove `.skip` and the bug comment on "should validate API authentication status")
- Modify: `frontend/test/e2e/E2E_STATUS.md` (bug #2 → fixed)
- Modify: `docs/integrations/marketing-agents-identity.md` (header path runs the same claims transformation; `auth-status` is cookie-only)

- [ ] **Step 1:** Edit the files.
- [ ] **Step 2: Validate**: `dotnet build`, `dotnet format --verify-no-changes`, relevant `dotnet test`, `npm run lint`.

### Manual verification on staging (Tester)
1. Client-credentials token for the staging E2E SP → `GET /api/catalog?pageSize=1` with `X-E2E-Test-Token: <token>` → **200** (was 403).
2. `POST /api/e2etest/auth` with `Authorization: Bearer <token>` → cookie → `GET /api/E2ETest/auth-status` with cookie → **200** `{authenticated:true, user:{claims:{<type>:[...]}}}` (was 400).
3. Garbage `X-E2E-Test-Token` → still **401**.

## Review Q&A (Thufir, head b536748)

**Q: Do Staging and Production use separate databases, given that header requests now create or update the `e2e-test-object-id` AppUser row?**

Yes, they are separate. Evidence:
- `PersistenceModule.AddPersistenceServices` (`backend/src/Anela.Heblo.Persistence/PersistenceModule.cs:24`) reads `ConnectionStrings:<EnvironmentName>`. On Staging that key is `ConnectionStrings:Staging`.
- `appsettings.Staging.json` and `appsettings.json` leave `ConnectionStrings:Staging` / `ConnectionStrings:Production` empty on purpose. The values come from Azure Key Vault, which `Program.cs:57-67` loads when the `KeyVault:Uri` app setting is set. Staging uses `kv-heblo-stg` and Production uses `kv-heblo-prod`, as separate secrets (`ConnectionStrings--Staging` / `ConnectionStrings--Production`, see `docs/architecture/development_guidelines.md:337-338`).
- The staging database is `Heblo_TST` and production is `Heblo_V3` (`docs/architecture/development_guidelines.md:312`). A read-only check against the staging DB on 2026-12-16 returned `current_database() = Heblo_TST`. Its `AppUsers` row with `EntraObjectId = 'e2e-test-object-id'` was created on 2026-07-07, which predates this PR, and its `LastLoginAt` was 2026-12-16 10:05 UTC, during the Tester's run on `staging-PR4727-b536748`.
- No new write target: the cookie path (`POST /api/e2etest/auth`, `E2ETestController.cs:66` → `E2ESessionService.cs:61` sign-in → `E2ETestAuthenticationMiddleware.cs:46` `AuthenticateAsync("E2ETestCookies")` → `PermissionClaimsTransformation.cs:54-57` `ResolveAsync`) already upserts this row and stamps `LastLoginAt` on every nightly E2E session. The header path (`E2ETestAuthenticationMiddleware.cs:102-103`) now runs the same transformation.
- The middleware is never registered in Production (`E2ETestAuthenticationMiddleware.ShouldBeRegistered`), so this write cannot happen there.
