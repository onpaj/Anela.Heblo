# Recommendations in KB Answers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Knowledge-base answers (`/knowledge-base`, MCP `AskKnowledgeBase`) use customer-care product-family recommendations (Doporučení), matched on a vocabulary shared between recommendation keywords and KB problem tags.

**Architecture:** ProductRecommendations implements a KnowledgeBase-owned contract `IRecommendationKnowledgeSource` (find by keywords/families, list vocabulary). KnowledgeBase implements a ProductRecommendations-owned contract `IProblemTagVocabulary` (KB problem tags for keyword autocomplete). `AskQuestionHandler` reads the question tags from the scoped recorder, resolves product tags to families via the product cache, injects matches into the prompt, returns and logs them.

**Tech Stack:** .NET 8, MediatR, EF Core + Npgsql (Postgres `text[]`), xUnit + FluentAssertions + Moq, Testcontainers (Integration), React + TanStack Query, NSwag client.

**Spec:** `docs/superpowers/specs/2026-12-12-recommendations-in-kb-answers-design.md`

## Global Constraints

- DTOs are classes, never records. Every `*Response` inherits `BaseResponse`.
- Cross-module access only through contract interfaces; the consumer owns the contract (pattern: `Features/Smartsupp/Contracts/ISmartsuppKnowledgeSource.cs` implemented in KnowledgeBase, registered in `KnowledgeBaseModule`).
- Matching is case-insensitive; KB tags are lowercase.
- Max **10** recommendations per answer; product matches first, then tag matches newest-first; de-duplicated by id.
- A product tag that matches products from more than **5** families is ignored.
- A recommendations lookup failure logs (LogError) and continues with none; never fails the answer.
- Recommendation keywords are always in the expansion library (not subject to the 200-tag cap), listed first, lowercased, deduplicated against KB tags.
- Keyword suggestions: union of recommendation keywords and KB problem tags matching `search` (case-insensitive substring), deduplicated case-insensitively, recommendation keywords first, limit 20.
- Permissions: no new checks. KB access suffices for recommendations in answers; keyword suggestions may return KB problem tags.
- Prompt without `{recommendations}` placeholder: append the rendered section to the end of the system prompt.
- New ErrorCodes are not expected.
- BE validation: `dotnet build` + `dotnet format`; FE: `CI=false npm run build` + `npm run lint`; FE tests via `npx react-scripts test --watchAll=false <path>`.
- BE tests: `dotnet build backend/test/Anela.Heblo.Tests` then `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~<Class>"`. Integration tests need `podman machine start`.

## Review Focus

1. **Question with recommendations but no document chunk above threshold** → model is called, not the fixed "nenašla jsem" answer. Test in Task 4.
2. **Recommendations repository throws** (DB hiccup) → answer still produced from chunks, no recommendations, error logged. Test in Task 4.
3. **Generic product tag** ("krém") hitting many families → ignored, prompt not flooded. Test in Task 3.
4. **Keyword typed with different casing than the tag** ("Atopická pokožka" vs `atopická pokožka`) → matches. Test in Task 1 (integration).
5. **Soft-deleted recommendation** → never injected, never in vocabulary. Test in Task 1 (integration).

---

### Task 1: Recommendation knowledge source (ProductRecommendations side)

**Files:**
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Contracts/IRecommendationKnowledgeSource.cs`
- Create: `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/Infrastructure/ProductRecommendationKnowledgeSource.cs`
- Modify: `backend/src/Anela.Heblo.Domain/Features/ProductRecommendations/IProductRecommendationRepository.cs`
- Modify: `backend/src/Anela.Heblo.Persistence/ProductRecommendations/ProductRecommendationRepository.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/ProductRecommendationsModule.cs` (register `IRecommendationKnowledgeSource` scoped)
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationRepositoryIntegrationTests.cs` (extend)
- Test: `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationKnowledgeSourceTests.cs`

**Interfaces:**
- Produces (contract, namespace `Anela.Heblo.Application.Features.KnowledgeBase.Contracts`):
  ```csharp
  public interface IRecommendationKnowledgeSource
  {
      Task<IReadOnlyList<RecommendationKnowledge>> FindAsync(
          IReadOnlyCollection<string> problemTags, IReadOnlyCollection<string> productFamilies,
          int limit, CancellationToken ct);
      Task<IReadOnlyList<string>> GetVocabularyAsync(CancellationToken ct); // lowercased, distinct
  }
  public enum RecommendationMatchKind { Product = 1, Tag = 2 }
  public class RecommendationKnowledge
  {
      public int Id { get; set; }
      public string ProductFamily { get; set; } = string.Empty;
      public string Text { get; set; } = string.Empty;
      public List<string> Keywords { get; set; } = [];
      public RecommendationMatchKind MatchedOn { get; set; }
      public string MatchedValue { get; set; } = string.Empty; // the tag, or the family code
  }
  ```
- Produces (repository):
  - `Task<IReadOnlyList<ProductRecommendation>> GetActiveByKeywordsAsync(IReadOnlyCollection<string> keywords, CancellationToken ct)` — active rows with any keyword equal case-insensitively to any input; newest `CreatedAt` first. Raw SQL: `EXISTS (SELECT 1 FROM unnest(r."Keywords") k WHERE lower(k) = ANY({lowered}))`. Empty input → empty list without a query.
  - `Task<IReadOnlyList<ProductRecommendation>> GetActiveByProductKeysAsync(RecommendationKeyType keyType, IReadOnlyCollection<string> productKeys, CancellationToken ct)` — newest first. Empty input → empty list.
  - Vocabulary reuses existing `GetDistinctKeywordsAsync(null, VocabularyLimit = 1000, ct)`.

- [ ] **Step 1: Write failing integration tests** (in the existing class, same container setup):
  - `GetActiveByKeywordsAsync_MatchesCaseInsensitively`: row keywords `["Atopická pokožka"]`, query `["atopická pokožka"]` → 1 row.
  - `GetActiveByKeywordsAsync_ExcludesDeleted`: deleted row with matching keyword → 0 rows.
  - `GetActiveByKeywordsAsync_OrdersNewestFirst`: two matches at T1, T2 → `[T2, T1]`.
  - `GetActiveByProductKeysAsync_ReturnsOnlyRequestedActiveFamilies`: rows `ABC001`, `XYZ002`, deleted `ABC001` → query `["ABC001"]` gives the one active row.
- [ ] **Step 2: Run** `dotnet test ... --no-build --filter "FullyQualifiedName~ProductRecommendationRepositoryIntegrationTests"` → FAIL (methods missing / compile error).
- [ ] **Step 3: Implement the two repository methods.**
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Write failing unit tests** `ProductRecommendationKnowledgeSourceTests` (mocked repository):
  - `FindAsync_PutsProductMatchesBeforeTagMatches` — MatchedOn Product first, `MatchedValue` = family key.
  - `FindAsync_DeduplicatesByIdKeepingProductMatch` — same row hit by both → one entry, MatchedOn Product.
  - `FindAsync_CapsAtLimit` — 12 matches, limit 10 → 10.
  - `FindAsync_TagMatchReportsTheMatchingTag` — keyword `Atopie`, tag `atopie` → `MatchedValue == "atopie"`.
  - `FindAsync_EmptyInputs_DoesNotQuery` — both empty → `[]`, repository never called.
  - `GetVocabularyAsync_ReturnsLowercasedDistinct` — `["Atopie","atopie","Akné"]` → `["atopie","akné"]`.
- [ ] **Step 6: Run** → FAIL. **Step 7: Implement** `ProductRecommendationKnowledgeSource`; register in module. **Step 8: Run** → PASS.
- [ ] **Step 9: Commit** `feat: recommendation knowledge source for KB answers`

### Task 2: Shared vocabulary (expansion library + keyword suggestions + input hint)

**Files:**
- Create: `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/Contracts/IProblemTagVocabulary.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/QuestionTagLibrary.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/KnowledgeBaseModule.cs` (register `IProblemTagVocabulary` → same scoped/lifetime as `QuestionTagLibrary`)
- Modify: `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/UseCases/GetRecommendationKeywords/GetRecommendationKeywordsHandler.cs`
- Modify: `frontend/src/components/catalog/detail/tabs/RecommendationsTab/KeywordChipInput.tsx` (placeholder `např. atopická pokožka`)
- Test: `backend/test/Anela.Heblo.Tests/KnowledgeBase/Services/QuestionTagLibraryTests.cs`, `backend/test/Anela.Heblo.Tests/Features/ProductRecommendations/ProductRecommendationHandlersTests.cs`, `frontend/.../RecommendationsTab/__tests__/KeywordChipInput.test.tsx`

**Interfaces:**
- Consumes: `IRecommendationKnowledgeSource.GetVocabularyAsync` (Task 1).
- Produces: `public interface IProblemTagVocabulary { Task<IReadOnlyList<string>> GetProblemTagsAsync(CancellationToken ct); }` — KB problem tags, most frequent first, from the existing cached counts (no recommendation keywords in it). `QuestionTagLibrary` implements it.

- [ ] **Step 1: Failing tests in `QuestionTagLibraryTests`:**
  - `BuildExpansionConfig_ListsRecommendationKeywordsFirst` — KB tags `[akné(5)]`, vocabulary `["atopická pokožka"]` → prompt contains `Problémy: atopická pokožka, akné`.
  - `BuildExpansionConfig_DeduplicatesKeywordAlsoUsedAsTag` — both contain `akné` → appears once.
  - `BuildExpansionConfig_KeywordsNotCountedInTagCap` — 200 KB tags + 3 keywords → all 203 listed.
  - `BuildExpansionConfig_VocabularyFailure_StillListsKbTags` — source throws → KB tags listed, error logged.
  - `GetProblemTagsAsync_ReturnsKbProblemTagsByFrequency`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** Cache the vocabulary under its own key with the same 10-minute `CacheDuration`. **Step 4: Run** → PASS.
- [ ] **Step 5: Failing handler tests** in `ProductRecommendationHandlersTests`:
  - `GetKeywords_MergesRecommendationKeywordsFirstThenTags` — repo `["Atopie"]`, tags `["akné","atopie"]`, search `null` → `["Atopie","akné"]`.
  - `GetKeywords_FiltersTagsBySearchCaseInsensitively` — search `"AKN"` → includes `akné`.
  - `GetKeywords_CapsAt20`.
  - `GetKeywords_TagSourceFailure_ReturnsRecommendationKeywordsOnly`.
- [ ] **Step 6: Run** → FAIL. **Step 7: Implement** (inject `IProblemTagVocabulary`; filter tags in memory with `Contains(search, OrdinalIgnoreCase)`). **Step 8: Run** → PASS.
- [ ] **Step 9: FE** — add test `shows the tag-style placeholder` (`getByPlaceholderText('např. atopická pokožka')`), run → FAIL, set placeholder, run → PASS.
- [ ] **Step 10: Commit** `feat: share vocabulary between recommendation keywords and KB problem tags`

### Task 3: Product tag → family matcher (KnowledgeBase side)

**Files:**
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/ProductFamilyMatcher.cs`
- Modify: `KnowledgeBaseModule.cs` (register scoped)
- Test: `backend/test/Anela.Heblo.Tests/KnowledgeBase/Services/ProductFamilyMatcherTests.cs`

**Interfaces:**
- Consumes: `IProductEnrichmentCache.GetProductLookupAsync` (`ProductEnrichmentEntry { ProductCode, ProductName, Url }`), `StringExtensions.NormalizeForSearch` (`Anela.Heblo.Xcc`).
- Produces: `public class ProductFamilyMatcher { public const int MaxFamiliesPerTag = 5; public const int FamilyKeyLength = 6; Task<IReadOnlyList<string>> MatchFamiliesAsync(IReadOnlyCollection<string> productTags, CancellationToken ct); }` → distinct upper-cased family keys (`code[..6]`).

Match rule: normalized tag is a substring of the normalized product name, or the normalized name is a substring of the normalized tag. Tags under 3 normalized chars are skipped. Codes shorter than 6 chars are skipped.

- [ ] **Step 1: Failing tests:**
  - `MatchesNameIgnoringCaseAndDiacritics` — product `MAS009 | Klidné nožky 50 ml`, tag `klidne nozky` → `["MAS009"[..6]]` = `["MAS009"]`.
  - `MatchesWhenNameIsInsideTag` — product name `Bisabolol sérum`, tag `bisabolol sérum na noc` → its family.
  - `ReturnsEachFamilyOnce` — two sizes `MAS009`, `MAS0091` share `MAS009` → one key.
  - `IgnoresTagHittingMoreThanFiveFamilies` — tag `krém` matching 6 families → `[]`.
  - `UnknownTag_ReturnsEmpty`, `EmptyTags_DoesNotLoadCache`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat: resolve KB product tags to product families`

### Task 4: Inject recommendations into the KB answer, response and log

**Files:**
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/AskQuestion/AskQuestionHandler.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/AskQuestion/AskQuestionRequest.cs` (response DTO)
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/RecommendationPromptFormatter.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/KnowledgeBaseOptions.cs` (default `AskQuestionSystemPrompt` gains section + `{recommendations}`)
- Modify: `backend/src/Anela.Heblo.Application/Shared/Rag/RagInteractionRecorder.cs`, `RagInteractionLogFactory.cs`
- Modify: `backend/src/Anela.Heblo.Domain/Features/Rag/RagInteractionLog.cs`, `backend/src/Anela.Heblo.Persistence/Rag/RagInteractionLogConfiguration.cs`
- Create: migration `AddRagInteractionLogRecommendationIds` (`dotnet ef migrations add AddRagInteractionLogRecommendationIds --project backend/src/Anela.Heblo.Persistence --startup-project backend/src/Anela.Heblo.API`)
- Test: `backend/test/Anela.Heblo.Tests/KnowledgeBase/UseCases/AskQuestionHandlerTests.cs`, `backend/test/Anela.Heblo.Tests/KnowledgeBase/Services/RecommendationPromptFormatterTests.cs`

**Interfaces:**
- Consumes: `IRecommendationKnowledgeSource.FindAsync` (Task 1), `ProductFamilyMatcher.MatchFamiliesAsync` (Task 3), `IRagInteractionRecorder.ProblemTags/ProductTags` (filled by `SearchDocumentsHandler`, same scope).
- Produces:
  - Response: `AskQuestionResponse.Recommendations: List<UsedRecommendation>`; `public class UsedRecommendation { int Id; string ProductFamily; string Excerpt /* first 200 chars */; RecommendationMatchKind MatchedOn; string MatchedValue; }`.
  - Recorder: `IReadOnlyList<int> RecommendationIds { get; }`, `void RecordRecommendations(IReadOnlyList<int> ids)`.
  - Log: `RagInteractionLog.RecommendationIds : List<int>` mapped `integer[]`, required, default `'{}'::integer[]`.
  - `RecommendationPromptFormatter`: `public const string Placeholder = "{recommendations}"; string Format(IReadOnlyList<RecommendationKnowledge> items, IReadOnlyDictionary<string, ProductEnrichmentEntry> products); string Apply(string systemPrompt, string section);` — `Apply` replaces the placeholder, or appends `"\n\n" + section` when absent (LogWarning once per process). Empty list → section `"(žádná)"`.

Entry format (spec, verbatim shape):
```
Řada <FAMILY> (<product names of that family, comma-separated, from the product lookup>) — klíčová slova: <keywords>
<text>
```
Entries separated by a blank line. Default prompt section (Czech, wording builder's call): these are verified recommendations from Anela customer care; prefer them when relevant; link products with their codes as usual; then `{recommendations}`.

Constant: `KnowledgeBaseConstants.MaxRecommendationsPerAnswer = 10`.

- [ ] **Step 1: Failing formatter tests:** `Format_RendersFamilyProductNamesKeywordsAndText`, `Format_Empty_ReturnsZadna`, `Apply_ReplacesPlaceholder`, `Apply_AppendsWhenPlaceholderMissing`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS.
- [ ] **Step 5: Failing handler tests** (extend existing setup; recorder mock returns tags):
  - `Ask_InjectsMatchedRecommendationsIntoPrompt` — source returns one rec → system prompt sent to the chat client contains its text.
  - `Ask_PassesProblemTagsAndMatchedFamiliesToSource` — recorder tags `["atopie"]`, product tags resolve to `["MAS009"]` → `FindAsync(["atopie"], ["MAS009"], 10, _)`.
  - `Ask_NoChunksButRecommendations_CallsModel` — empty chunks, one rec → chat client called, answer is the model's, `Sources` empty, `Recommendations` has 1.
  - `Ask_NoChunksNoRecommendations_ReturnsFixedAnswer` — unchanged behaviour.
  - `Ask_RecommendationSourceThrows_AnswersWithoutThem` — source throws `InvalidOperationException` → `Success == true`, prompt contains `(žádná)`, error logged.
  - `Ask_RecordsUsedRecommendationIds` — `recorder.RecordRecommendations([id])` called.
  - `Ask_ResponseListsRecommendationsWithMatch` — `MatchedOn`, `MatchedValue`, `Excerpt` ≤ 200 chars.
- [ ] **Step 6: Run** → FAIL. **Step 7: Implement** handler changes, recorder + factory + entity + configuration. **Step 8: Add migration**; check it only adds the column. **Step 9: Run** handler + `RagInteractionLog` related tests → PASS.
- [ ] **Step 10:** `dotnet build` + `dotnet format` clean.
- [ ] **Step 11: Commit** `feat: use product recommendations in KB answers`

### Task 5: Show used recommendations in the KB answer UI

**Files:**
- Regenerate: `frontend/src/api/generated/api-client.ts` (`dotnet msbuild -t:GenerateFrontendClientManual` on the API project; keep only hunks for `AskQuestionResponse`, `UsedRecommendation`, `RecommendationMatchKind`)
- Modify: `frontend/src/components/knowledge-base/KnowledgeBaseSearchAskTab.tsx`
- Test: `frontend/src/components/knowledge-base/__tests__/KnowledgeBaseSearchAskTab.test.tsx` (create)

**Interfaces:**
- Consumes: `AskQuestionResponse.recommendations: UsedRecommendation[]` from Task 4 (generated enum is a string or number — check the generated file, see memory gotcha "generated client enums are strings").

UI: below `SourceAccordion`, a `RecommendationAccordion` styled like it, header `Doporučení (<n>)`, hidden when empty; each row `Řada <productFamily> — shoda na <matchedValue>` plus the excerpt. Follow `docs/design/ui_design_document.md`.

- [ ] **Step 1: Failing tests:** `renders used recommendations with match value` (mock `useAskQuestion` data with one rec → text `Doporučení (1)` and `shoda na atopie`), `hides recommendation section when none`.
- [ ] **Step 2: Run** `npx react-scripts test --watchAll=false src/components/knowledge-base/__tests__/KnowledgeBaseSearchAskTab.test.tsx` → FAIL.
- [ ] **Step 3: Implement.** **Step 4: Run** → PASS.
- [ ] **Step 5:** `CI=false npm run build` + `npm run lint` clean.
- [ ] **Step 6: Commit** `feat: show recommendations used by a KB answer`

### Task 6: Process docs

**Files:**
- Modify: `docs/processes/flow-knowledge-base-ask.md` — data flow steps for tag/family matching, prompt section and append fallback, no-chunks change, `RecommendationIds` log column, response field; add `owns` entries for `ProductFamilyMatcher.cs`, `RecommendationPromptFormatter.cs`, `Contracts/IRecommendationKnowledgeSource.cs`; quirks: vocabulary up to 10 min stale, Smartsupp/Article don't use recommendations.
- Modify: `docs/processes/module-product-recommendations.md` — now consumed by the KB; keyword suggestions include KB problem tags; owns `Infrastructure/ProductRecommendationKnowledgeSource.cs`.
- Modify: `docs/features/product-recommendations.md` — "Next phase" item done; link the spec.

- [ ] **Step 1: Edit docs.** **Step 2: Run** `python3 scripts/process-docs/check.py index` → exit 0. **Step 3: Commit** `docs: recommendations in KB answers`
