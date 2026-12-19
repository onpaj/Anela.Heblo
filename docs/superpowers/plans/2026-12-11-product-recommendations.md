# Product Recommendations (Doporučení) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Customer care can add, edit and soft-delete free-text recommendations with free-text keywords per product family, on a new "Doporučení" tab of the catalog product detail.

**Architecture:** New vertical slice `ProductRecommendations` (Domain entity + repository interface, Persistence EF config/repository/migration, Application MediatR handlers, API controller), its own permission feature `Customer_ProductRecommendations`, and a self-contained React tab (list + add/edit modal + keyword chip input) wired into `CatalogDetailTabs`. Keywords are a Postgres `text[]` column. The family key is derived server-side from `CatalogAggregate.ProductFamily`.

**Tech Stack:** .NET 8, EF Core + Npgsql, MediatR, xUnit + FluentAssertions + Moq, Testcontainers (Postgres); React + TypeScript, React Query, Tailwind, lucide-react, Jest/RTL via `react-scripts test`, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-11-product-recommendations-design.md`

## Global Constraints

- DTOs are **classes**, never records. Every `*Response` inherits `BaseResponse`.
- Product types allowed: `ProductType.Product` and `ProductType.Goods` only. Material, SemiProduct, Set, UNDEFINED are rejected.
- Family key = `CatalogAggregate.ProductFamily` (first 6 chars, or the whole code if shorter), upper-cased. Never re-implement the rule; never accept a key from the client.
- `KeyType` enum `RecommendationKeyType { ProductFamily = 1 }` is part of every lookup.
- Limits: text 1–4000 chars after trim; keyword max 50 chars after trim; max 20 keywords per record; keywords de-duplicated case-insensitively, first spelling wins, empty ones dropped, original casing kept.
- Soft delete only (`IsDeleted`, `DeletedAt`, `DeletedByUserId`, `DeletedByUsername`); every read filters `IsDeleted == false`.
- Any user with write permission may edit/delete any record. Last write wins.
- Permission feature key `Customer_ProductRecommendations`, label `"Doporučení produktů"`, `hasWrite: true` → `customer.product_recommendations.read` / `.write`. **Not** added to any `seedGroups` entry.
- Error codes live in a new **41XX** range.
- Timestamps: `DateTime.UtcNow` (same as Journal).
- FE API calls go through the generated client via `getAuthenticatedApiClient()` (as `useJournal.ts` does). If a hand-built fetch is ever needed, use an absolute URL `${apiClient.baseUrl}...`.
- No browser `confirm()`/`alert()`; delete confirmation is in-page.
- UI copy is Czech.

## Review Focus

1. **Different sizes, same family:** a record added on `AKL001030` must show on `AKL001100`. Pinned in Task 3 (`List_ReturnsRecordsOfWholeFamily`).
2. **Product code unknown to the catalog, or a Material/Set code sent straight to the API:** must be rejected with a clear error, not stored under a garbage key. Pinned in Task 3 (`Create_RejectsMaterial`, `Create_RejectsUnknownProduct`).
3. **Keyword near-duplicates and whitespace (`" Alergie "`, `"alergie"`, `""`):** one chip `Alergie`. Pinned in Task 1 (`NormalizeKeywords_*`) and Task 5 (chip input ignores duplicates).
4. **Editing/deleting a record someone else already deleted:** returns not-found, the UI shows the Czech error and refreshes the list. Pinned in Task 3 (`Update_DeletedRecord_ReturnsNotFound`) and Task 5 (mutation error shown).
5. **User with read but not write permission:** sees the list, no add/edit/delete controls; the API rejects writes. Pinned in Task 5 (`hides actions without write permission`); API side covered by `[FeatureAuthorize(..., AccessLevel.Write)]` in Task 4.

---

### Task 1: Domain entity and repository interface

**Files:**
- Create: `backend/src/Anela.Heblo.Domain/Features/ProductRecommendations/RecommendationKeyType.cs`
- Create: `backend/src/Anela.Heblo.Domain/Features/ProductRecommendations/ProductRecommendation.cs`
- Create: `backend/src/Anela.Heblo.Domain/Features/ProductRecommendations/IProductRecommendationRepository.cs`
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationTests.cs`

**Interfaces:**
- Produces:
  - `enum RecommendationKeyType { ProductFamily = 1 }`
  - `class ProductRecommendation : IEntity<int>` with public get/set props: `int Id`, `RecommendationKeyType KeyType`, `string ProductKey`, `string Text`, `List<string> Keywords`, `DateTime CreatedAt`, `string CreatedByUserId`, `string? CreatedByUsername`, `DateTime? ModifiedAt`, `string? ModifiedByUserId`, `string? ModifiedByUsername`, `bool IsDeleted`, `DateTime? DeletedAt`, `string? DeletedByUserId`, `string? DeletedByUsername`
  - constants `MaxTextLength = 4000`, `MaxKeywordLength = 50`, `MaxKeywords = 20`, `MaxProductKeyLength = 50`
  - `static ProductRecommendation Create(RecommendationKeyType keyType, string productKey, string text, IEnumerable<string>? keywords, string userId, string? username, DateTime now)`
  - `void Update(string text, IEnumerable<string>? keywords, string userId, string? username, DateTime now)`
  - `void SoftDelete(string userId, string? username, DateTime now)`
  - `static List<string> NormalizeKeywords(IEnumerable<string>? raw)`
  - `static string? ValidateText(string? text)` / `static string? ValidateKeywords(IEnumerable<string>? raw)`: return `null` when valid, otherwise a short reason (`"text_required"`, `"text_too_long"`, `"keyword_too_long"`, `"too_many_keywords"`). `Create`/`Update` throw `ArgumentException` on invalid input (handlers pre-validate with these helpers).
  - `interface IProductRecommendationRepository`:
    - `Task<IReadOnlyList<ProductRecommendation>> GetActiveByKeyAsync(RecommendationKeyType keyType, string productKey, CancellationToken ct)` (newest `CreatedAt` first)
    - `Task<ProductRecommendation?> GetActiveByIdAsync(int id, CancellationToken ct)` (tracked; null when missing or deleted)
    - `Task<IReadOnlyList<string>> GetDistinctKeywordsAsync(string? search, int limit, CancellationToken ct)`
    - `Task AddAsync(ProductRecommendation entity, CancellationToken ct)`
    - `Task SaveChangesAsync(CancellationToken ct)`

- [ ] **Step 1: Write the failing tests** (xUnit + FluentAssertions)
  - `Create_TrimsAndUppercasesKey_TrimsText`: `Create(ProductFamily, " akl001 ", "  Vhodné pro alergiky ", null, "u1", "Jana", t)` → `ProductKey == "AKL001"`, `Text == "Vhodné pro alergiky"`, `Keywords` empty, `CreatedAt == t`, `ModifiedAt == null`, `IsDeleted == false`.
  - `NormalizeKeywords_TrimsDropsEmptyAndDedupesCaseInsensitive`: `[" Alergie ", "alergie", "", "  ", "Citlivá pleť"]` → `["Alergie", "Citlivá pleť"]`.
  - `ValidateKeywords_RejectsTooLongAndTooMany`: a 51-char keyword → `"keyword_too_long"`; 21 distinct keywords → `"too_many_keywords"`; 20 distinct → `null`; 21 entries of which 2 duplicates (19 distinct) → `null` (count is after normalisation).
  - `ValidateText_RejectsEmptyAndTooLong`: `"   "` → `"text_required"`; 4001 chars → `"text_too_long"`; 4000 chars → `null`.
  - `Create_Throws_OnInvalidText`: `""` → `ArgumentException`.
  - `Update_SetsModifiedFields_KeepsCreatedFields`.
  - `SoftDelete_SetsDeletedFields`.

- [ ] **Step 2: Run tests, verify they fail (compile errors)**

Run: `dotnet build backend/test/Anela.Heblo.Tests && dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~ProductRecommendationTests"`
Expected: build FAIL, types missing.

- [ ] **Step 3: Implement the three domain files** matching the Interfaces block. Namespace `Anela.Heblo.Domain.Features.ProductRecommendations`.

- [ ] **Step 4: Run tests, verify they pass** (same command, expected: all PASS).

- [ ] **Step 5: Commit** `feat: add ProductRecommendation domain entity`

---

### Task 2: Persistence (EF config, repository, migration)

**Files:**
- Create: `backend/src/Anela.Heblo.Persistence/ProductRecommendations/ProductRecommendationConfiguration.cs`
- Create: `backend/src/Anela.Heblo.Persistence/ProductRecommendations/ProductRecommendationRepository.cs`
- Modify: `backend/src/Anela.Heblo.Persistence/ApplicationDbContext.cs` (add `DbSet<ProductRecommendation> ProductRecommendations`, next to the Journal DbSets)
- Create: migration `AddProductRecommendations` in `backend/src/Anela.Heblo.Persistence/Migrations/`
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationRepositoryIntegrationTests.cs`

**Interfaces:**
- Consumes: Task 1 entity + `IProductRecommendationRepository`.
- Produces: `ProductRecommendationRepository(ApplicationDbContext context) : IProductRecommendationRepository`.

Mapping: table `ProductRecommendations`, schema `public`. `KeyType` stored as int. `ProductKey` `varchar(50)` required. `Text` `varchar(4000)` required. `Keywords` `HasColumnType("text[]")`, required, `HasDefaultValueSql("'{}'::text[]")` (same as `RagInteractionLogConfiguration`). User id/name columns `varchar(100)`. Index `(KeyType, ProductKey)` (name `IX_ProductRecommendations_KeyType_ProductKey`). GIN index on `Keywords` (`.HasMethod("gin")`).

`GetDistinctKeywordsAsync`: load the `Keywords` arrays of non-deleted rows with `AsNoTracking`, then in memory flatten, dedupe case-insensitively (first spelling wins), filter `Contains(search, OrdinalIgnoreCase)` when `search` is not blank, order alphabetically (`StringComparer.Create(new CultureInfo("cs-CZ"), true)`), take `limit`. Same reasoning as `RagInteractionLogRepository.GetTagCountsAsync`: low volume, and it avoids depending on EF translating `SelectMany` over primitive collections.

- [ ] **Step 1: Write failing integration tests.** Copy the container setup from `backend/test/Anela.Heblo.Tests/KnowledgeBase/Integration/RagInteractionLogTagsIntegrationTests.cs` (`[Trait("Category", "Integration")]`, `PostgreSqlBuilder`, `EnsureCreatedAsync`, `.AllowManyServiceProviders()`). **Assert through a second context** (see `gotcha_findasync_aliasing_makes_persistence_tests_vacuous`).
  - `AddAndGetActiveByKey_RoundTripsKeywordsArray`: add with keywords `["Alergie","Citlivá pleť"]`; new context `GetActiveByKeyAsync(ProductFamily,"AKL001")` returns 1 with the same keywords in order.
  - `GetActiveByKey_ExcludesDeletedAndOtherKeys_NewestFirst`: rows for AKL001 (t1, t2), AKL002, one deleted AKL001 → returns the two AKL001 rows, t2 first.
  - `GetActiveById_ReturnsNullForDeleted`.
  - `GetDistinctKeywords_DedupesCaseInsensitive_FiltersAndLimits`: rows with `["Alergie","suchá pleť"]`, `["alergie","Akné"]`, deleted `["Smazané"]` → `search=null, limit=20` → `["Akné","Alergie","suchá pleť"]`; `search="ALE"` → `["Alergie"]`; `limit=1` → 1 item.

- [ ] **Step 2: Run, verify fail.** Needs a container runtime: `podman machine start` first if not running (docker is aliased to podman).
Run: `dotnet build backend/test/Anela.Heblo.Tests && dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~ProductRecommendationRepositoryIntegrationTests"`
Expected: build FAIL.

- [ ] **Step 3: Implement configuration, repository, DbSet.**

- [ ] **Step 4: Add migration.**
Run: `cd backend/src/Anela.Heblo.Persistence && dotnet ef migrations add AddProductRecommendations --startup-project ../Anela.Heblo.API`
Expected: new migration creates only the `ProductRecommendations` table and its two indexes. Delete and regenerate if it touches anything else. Migrations auto-apply at startup.

- [ ] **Step 5: Run tests, verify pass.** Same command, all PASS.

- [ ] **Step 6: Commit** `feat: persist product recommendations`

---

### Task 3: Application use cases, error codes, module registration

**Files:**
- Create under `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/`:
  - `Contracts/ProductRecommendationDto.cs`
  - `Contracts/GetProductRecommendationsRequest.cs` (+ `GetProductRecommendationsResponse`)
  - `Contracts/CreateProductRecommendationRequest.cs` (+ response)
  - `Contracts/UpdateProductRecommendationRequest.cs` (+ response)
  - `Contracts/DeleteProductRecommendationRequest.cs` (+ response)
  - `Contracts/GetRecommendationKeywordsRequest.cs` (+ response)
  - `Services/ProductFamilyKeyResolver.cs`
  - `UseCases/<UseCase>/<UseCase>Handler.cs` for each of the five
  - `ProductRecommendationsModule.cs`
- Modify: `backend/src/Anela.Heblo.Application/ApplicationModule.cs` (call `services.AddProductRecommendationsModule();` next to `AddJournalModule()`)
- Modify: `backend/src/Anela.Heblo.Application/Shared/ErrorCodes.cs` (new 41XX block before the 90XX block)
- Modify: `backend/test/Anela.Heblo.Tests/ErrorHandlingTests.cs` (add the 41XX bucket + assertion, same style as 40XX)
- Modify: `frontend/src/i18n.ts` (Czech and English messages for each new code, next to `MarketingAdsInvalidAgentRun`)
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationHandlersTests.cs`, `ProductFamilyKeyResolverTests.cs`

**Interfaces:**
- Consumes: Task 1 entity/repository; `ICatalogRepository.GetByIdAsync(string productCode, CancellationToken)` → `CatalogAggregate?` (`.Type`, `.ProductFamily`); `ICurrentUserService.GetCurrentUser()` (`IsAuthenticated`, `Id`, `Name`), as in `UpdateJournalEntryHandler`.
- Produces:
  - Error codes (all `[HttpStatusCode(...)]` attributed):
    - `ProductRecommendationNotFound = 4101` (NotFound, params `id`)
    - `ProductRecommendationInvalidText = 4102` (BadRequest, params `reason`)
    - `ProductRecommendationInvalidKeywords = 4103` (BadRequest, params `reason`)
    - `ProductRecommendationProductNotFound = 4104` (NotFound, params `productCode`)
    - `ProductRecommendationProductTypeNotSupported = 4105` (BadRequest, params `productCode`)
    - `ProductRecommendationUnauthorized = 4106` (Unauthorized)
  - `ProductFamilyKeyResolver(ICatalogRepository)`: `Task<KeyResolution> ResolveAsync(string productCode, CancellationToken ct)`, where `KeyResolution` is a small result class with `string? ProductKey`, `ErrorCodes? Error`. Allowed types: Product, Goods. Blank code → `ProductRecommendationProductNotFound`.
  - `ProductRecommendationDto` (class): `int Id`, `string ProductKey`, `string Text`, `List<string> Keywords`, `DateTime CreatedAt`, `string? CreatedByUsername`, `DateTime? ModifiedAt`, `string? ModifiedByUsername`
  - `GetProductRecommendationsRequest { string ProductCode }` → `GetProductRecommendationsResponse { string ProductKey; List<ProductRecommendationDto> Items }`
  - `CreateProductRecommendationRequest { string ProductCode; string Text; List<string> Keywords }` → `CreateProductRecommendationResponse { ProductRecommendationDto Item }`
  - `UpdateProductRecommendationRequest { [JsonIgnore] int Id; string Text; List<string> Keywords }` → `UpdateProductRecommendationResponse { ProductRecommendationDto Item }` (`Id` set by the controller from the route)
  - `DeleteProductRecommendationRequest { int Id }` → `DeleteProductRecommendationResponse` (no extra fields)
  - `GetRecommendationKeywordsRequest { string? Search }` → `GetRecommendationKeywordsResponse { List<string> Keywords }`; handler limit = 20 (named constant).

Validation happens inside handlers using `ProductRecommendation.ValidateText`/`ValidateKeywords` and returns the 41XX codes, so the FE gets a translated message. This replaces the spec's "FluentValidation validators" line: `ValidationBehavior` throws `ValidationException`, which would reach the FE as a generic 400 without a translatable code. No validator registration is needed.

- [ ] **Step 1: Write failing tests** (Moq repositories, fixed clock via `DateTime.UtcNow` tolerance or by not asserting exact timestamps):
  - Resolver: `Resolve_Product_ReturnsFamily` (`AKL001030`, Product → `AKL001`); `Resolve_Goods_ReturnsFamily`; `Resolve_ShortCode_ReturnsWholeCodeUpper` (`ab1`, Goods → `AB1`); `Create_RejectsMaterial` / `Resolve_Material_ReturnsTypeNotSupported` (also Set, SemiProduct); `Create_RejectsUnknownProduct` (catalog returns null → 4104).
  - `List_ReturnsRecordsOfWholeFamily`: request with `AKL001100` queries the repo with `(ProductFamily, "AKL001")`, maps items and sets `ProductKey`.
  - `Create_StoresKeyDerivedFromCatalog_AndCurrentUser`: request `ProductCode="AKL001030"` → `AddAsync` called with `ProductKey=="AKL001"`, `CreatedByUserId` = current user id, normalised keywords; `SaveChangesAsync` called once.
  - `Create_InvalidText_Returns4102_DoesNotSave`; `Create_TooManyKeywords_Returns4103_DoesNotSave`.
  - `Update_ChangesTextAndKeywords_SetsModifiedBy`; `Update_DeletedRecord_ReturnsNotFound` (repo returns null → 4101).
  - `Delete_SoftDeletes_SetsDeletedBy`; `Delete_Missing_ReturnsNotFound`.
  - `Keywords_PassesSearchAndLimit20`.
  - `AnyWrite_Unauthenticated_Returns4106`.
- [ ] **Step 2: Run, verify fail.**
Run: `dotnet build backend/test/Anela.Heblo.Tests && dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~ProductRecommendation|FullyQualifiedName~ProductFamilyKeyResolver"`
- [ ] **Step 3: Implement** contracts, resolver, handlers, error codes, module (`AddScoped<IProductRecommendationRepository, ProductRecommendationRepository>()`, `AddScoped<ProductFamilyKeyResolver>()`), the `ApplicationModule` call, the ErrorHandlingTests bucket, and i18n strings. Czech copy:
  - 4101 `"Doporučení nebylo nalezeno (možná ho mezitím někdo smazal)."`
  - 4102 `"Text doporučení je povinný a může mít nejvýše 4000 znaků."`
  - 4103 `"Klíčová slova: nejvýše 20 slov, každé nejvýše 50 znaků."`
  - 4104 `"Produkt {{productCode}} nebyl v katalogu nalezen."`
  - 4105 `"Doporučení lze přidávat jen k produktům a zboží."`
  - 4106 `"Pro tuto akci nemáte oprávnění."`
- [ ] **Step 4: Run tests, verify pass**, plus `--filter "FullyQualifiedName~ErrorHandlingTests"` and the `*Response must inherit BaseResponse` contract test (`--filter "FullyQualifiedName~BaseResponse"`).
- [ ] **Step 5: Commit** `feat: product recommendation use cases`

---

### Task 4: API controller, permission feature, generated clients

**Files:**
- Modify: `access-matrix.json` (add feature `{ "key": "Customer_ProductRecommendations", "label": "Doporučení produktů", "hasWrite": true }` right after `Customer_KnowledgeBase`; **no** `seedGroups` changes, no route entry since there's no page)
- Regenerated (Debug build runs `AccessMatrixGen`): `Feature.generated.cs`, `AccessRoles.generated.cs`, `AccessMatrix.generated.cs`, `frontend/src/auth/accessMatrix.generated.ts`, `access-matrix-entra.generated.json`
- Create: `backend/src/Anela.Heblo.API/Controllers/ProductRecommendationsController.cs`
- Regenerated: `frontend/src/api/generated/api-client.ts` (`dotnet msbuild -t:GenerateFrontendClientManual`, see `docs/development/api-client-generation.md`). Keep only the hunks this feature adds (see `gotcha_api_client_regen_breaks_on_stale_isnd`).
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationsControllerTests.cs`

**Interfaces:**
- Consumes: Task 3 requests/responses.
- Produces: route `api/product-recommendations` (explicit `[Route("api/product-recommendations")]`), class-level `[FeatureAuthorize(Feature.Customer_ProductRecommendations)]`, inheriting `BaseApiController`, using `HandleResponse`:
  - `GET ""` `[FromQuery] GetProductRecommendationsRequest` → `GetProductRecommendationsResponse`
  - `GET "keywords"` `[FromQuery] GetRecommendationKeywordsRequest` → `GetRecommendationKeywordsResponse`
  - `POST ""` + `[FeatureAuthorize(..., AccessLevel.Write)]` → `CreateProductRecommendationResponse` (200 via `HandleResponse`; no `CreatedAtAction`, there's no get-by-id)
  - `PUT "{id:int}"` + Write → sets `request.Id = id` → `UpdateProductRecommendationResponse`
  - `DELETE "{id:int}"` + Write → `DeleteProductRecommendationResponse`
  - Generated TS client method names (NSwag default `controller_Action`): `productRecommendations_GetRecommendations`, `productRecommendations_GetKeywords`, `productRecommendations_Create`, `productRecommendations_Update`, `productRecommendations_Delete`. Name the controller actions `GetRecommendations`, `GetKeywords`, `Create`, `Update`, `Delete`, and confirm the generated names after regeneration.

- [ ] **Step 1: Write failing controller tests** (mock `IMediator`, same style as existing controller tests in `backend/test/Anela.Heblo.Tests`): `Update_SetsIdFromRoute`; `Create_ReturnsOk_WhenSuccess`; `Delete_NotFound_Returns404` (response with 4101). Also a reflection test `WriteActions_RequireWriteAccess`: POST/PUT/DELETE carry `FeatureAuthorize` with `AccessLevel.Write`, GETs don't.
- [ ] **Step 2: Run, verify fail.**
- [ ] **Step 3: Add the feature to `access-matrix.json`, build (`dotnet build backend/src/Anela.Heblo.API`), implement the controller.**
- [ ] **Step 4: Run tests, verify pass,** plus `--filter "FullyQualifiedName~AccessMatrix"` (matrix contract tests).
- [ ] **Step 5: Regenerate the TS client**, confirm the five methods and `ProductRecommendationDto` exist, `git diff --stat frontend/src/api/generated` shows only feature-related hunks.
- [ ] **Step 6: Commit** `feat: product recommendations API and permission`

---

### Task 5: Frontend tab, modal, keyword input

**Files:**
- Create: `frontend/src/api/hooks/useProductRecommendations.ts`
- Modify: `frontend/src/api/client.ts` (`QUERY_KEYS.productRecommendations: ["productRecommendations"] as const`)
- Create: `frontend/src/components/catalog/detail/tabs/Recommendations/RecommendationsTab.tsx`
- Create: `frontend/src/components/catalog/detail/tabs/Recommendations/RecommendationFormModal.tsx`
- Create: `frontend/src/components/catalog/detail/tabs/Recommendations/KeywordChipInput.tsx`
- Create: `frontend/src/components/catalog/detail/tabs/Recommendations/permissions.ts` (`RECOMMENDATIONS_READ = "customer.product_recommendations.read"`, `RECOMMENDATIONS_WRITE = "customer.product_recommendations.write"`)
- Modify: `frontend/src/components/catalog/detail/CatalogDetailTabs.tsx` (tab union gets `"recommendations"`, button + panel)
- Modify: `frontend/src/components/pages/CatalogDetail.tsx` (tab union type and the tab→component name map at line ~68)
- Test: `frontend/src/components/catalog/detail/tabs/Recommendations/__tests__/RecommendationsTab.test.tsx`, `KeywordChipInput.test.tsx`; extend the existing `CatalogDetailTabs` test if there is one in `frontend/src/components/catalog/detail/__tests__/`

**Interfaces:**
- Consumes: Task 4 generated client methods and DTO types; `usePermissionsContext().hasPermission(string)` from `frontend/src/auth/PermissionsContext`.
- Produces:
  - `useProductRecommendations(productCode: string)` → React Query result of `GetProductRecommendationsResponse` (key `[...QUERY_KEYS.productRecommendations, "list", productCode]`, `enabled: !!productCode`)
  - `useRecommendationKeywords(search: string)` (key `[..., "keywords", search]`, `staleTime` 60 s)
  - `useCreateProductRecommendation()`, `useUpdateProductRecommendation()`, `useDeleteProductRecommendation()`: on success, invalidate the whole `QUERY_KEYS.productRecommendations` prefix (list + keywords). On error, also invalidate the list (so a record deleted by someone else disappears).
  - `<RecommendationsTab productCode={string} />`: owns its own modal and delete-confirm state (no props threaded through `CatalogDetail`).
  - `<KeywordChipInput value={string[]} onChange={(next: string[]) => void} />`: Enter or comma commits the trimmed text. Empty or case-insensitive duplicate is ignored. × removes a chip. Backspace on empty input removes the last chip. Suggestions dropdown from `useRecommendationKeywords(input)` excludes already-chosen keywords (case-insensitive); clicking one adds it. Shows a counter when at 20 and stops adding.
  - Tab visible when `item.type === ProductType.Product || item.type === ProductType.Goods` **and** `hasPermission(RECOMMENDATIONS_READ)`. Label `Doporučení`, icon `Lightbulb` (lucide). Classes copied from the Deník tab button, including the dark-mode ones.

UI details (copy fixed by spec, layout per `docs/design/ui_design_document.md`; mirror `JournalTab` loading/error/empty states):
- Header: `Doporučení pro rodinu {productKey} ({count})`. Button `Přidat doporučení` only with write permission.
- Card: text with `whitespace-pre-wrap`, keyword chips, footer `Přidal(a) {createdByUsername} {d. M. yyyy}` and, if `modifiedAt`, ` · Upraveno {modifiedByUsername} {d. M. yyyy}`. Edit (`Edit2`) and delete (`Trash2`) icons only with write permission.
- Empty state: `Zatím žádná doporučení pro tuto produktovou rodinu.`
- Delete confirm: inline in the card (`Opravdu smazat?` + `Smazat` / `Zrušit`), no browser dialog.
- Modal: title `Nové doporučení` / `Upravit doporučení`. Textarea (label `Doporučení`, `maxLength` 4000, character counter). `KeywordChipInput` (label `Klíčová slova`). `Uložit` disabled while text is blank or the mutation is pending. On API error, show the translated message from the error code (read it from the caught `SwaggerException`, see `gotcha_generated_client_throws_on_non200`) and keep the modal open.

- [ ] **Step 1: Write failing tests** (`react-scripts test`; mock hooks and `PermissionsContext` with `jest.mock`; beware CRA `resetMocks` stripping `jest.fn(impl)` in factories, so set return values in `beforeEach`):
  - `shows records with keywords and author` (two items, chips rendered, `Upraveno` shown only for the modified one)
  - `shows empty state`
  - `hides actions without write permission` (no `Přidat doporučení`, no edit/delete buttons)
  - `delete asks inline then calls mutation with id`
  - `shows translated error when save fails and keeps modal open`
  - KeywordChipInput: `adds trimmed keyword on Enter`, `ignores case-insensitive duplicate`, `adds on comma`, `removes on ×`, `backspace on empty input removes last`, `stops at 20`
  - Tabs: `shows Doporučení tab for Product and Goods with read permission`, `hides it for Material and without permission`
- [ ] **Step 2: Run, verify fail.**
Run: `cd frontend && CI=true npx react-scripts test --watchAll=false src/components/catalog/detail`
- [ ] **Step 3: Implement** hooks, components, tab wiring.
- [ ] **Step 4: Run tests, verify pass,** then `cd frontend && CI=false npm run build && npm run lint`. Both clean. (`npm run build` is the type gate, not `tsc`.)
- [ ] **Step 5: Commit** `feat: Doporučení tab on product detail`

---

### Task 6: E2E spec, docs, final validation

**Files:**
- Create: `frontend/test/e2e/catalog/product-recommendations.spec.ts`
- Modify (only if needed): `frontend/test/e2e/fixtures/test-data.ts` (a Product-type catalog item to open; reuse an existing `TestCatalogItems` entry of type Product if there is one)
- Create: `docs/features/product-recommendations.md`
- Create: `docs/processes/module-product-recommendations.md` (from `docs/processes/_TEMPLATE_MODULE.md`), then run `python3 scripts/process-docs/check.py index`

**Interfaces:**
- Consumes: everything above.

- [ ] **Step 1: Write the E2E spec**: `navigateToApp()` auth. Open a Product fixture's detail, open `Doporučení`, add a record with text `E2E doporučení {timestamp}` and keywords `e2e`, `test`, verify it's listed, edit the text, verify `Upraveno`, delete it with the inline confirm, verify it's gone. Use `getByRole(..., { exact: true })` for short Czech labels. Throw (don't skip) if the fixture is missing. This runs nightly against staging after deploy. Locally just make sure it compiles and lints (`npm run lint`). The E2E super_user session has every permission.
- [ ] **Step 2: Write the feature doc**: purpose (customer-care knowledge for future KB answers, not the Journal), family key rule, allowed types, permissions, endpoints, data model, the **manual post-deploy step** (grant `customer.product_recommendations.read/write` to groups in the admin page on staging and prod; catalog detail also needs `products.catalog.read`, which `Poradenstvi` lacks unless its members are in `Zamestnanec`), and the planned next phase (KB usage, possible material key type).
- [ ] **Step 3: Write the process module doc** with `owns:` globs for the new backend/frontend paths. Run `python3 scripts/process-docs/check.py index`. Expected: exit 0, index updated.
- [ ] **Step 4: Full validation.**
  - `dotnet build` (solution at repo root), `dotnet format --verify-no-changes` (run `dotnet format` first if it fails)
  - `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~ProductRecommendation|FullyQualifiedName~ErrorHandlingTests|FullyQualifiedName~AccessMatrix|FullyQualifiedName~BaseResponse"`: all PASS (integration tests need podman running)
  - `cd frontend && CI=false npm run build && npm run lint`: clean
- [ ] **Step 5: Commit** `docs: product recommendations feature and process docs; e2e spec`
