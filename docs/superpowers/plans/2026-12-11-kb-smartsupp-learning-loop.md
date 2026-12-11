# Knowledge Base Learning Loop from Smartsupp Chats — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A weekly Hangfire job that indexes settled Smartsupp conversations from Heblo's own tables into the knowledge base, skipping chats without advice via a Haiku relevance filter.

**Architecture:** Smartsupp exposes a new read contract (`ISmartsuppConversationExportSource`, Smartsupp-owned, Smartsupp-implemented — same direction as the existing `ISmartsuppKnowledgeSource`; KnowledgeBase already references `Features.Smartsupp.Contracts`). A new KnowledgeBase job picks candidates by comparing settled conversations with KB documents whose `SourcePath` starts with `smartsupp/`, and sends each transcript through the existing `IndexDocumentRequest` pipeline with a new `ApplyRelevanceFilter` flag. The filter runs in `DocumentIndexingService` before the strategy; a "no advice" verdict stores the document with new status `Skipped` and no chunks.

**Tech Stack:** .NET 8, MediatR, EF Core (Postgres / InMemory in tests), Microsoft.Extensions.AI `IChatClient` (Anthropic), Hangfire `IRecurringJob` (auto-discovered by `AddRecurringJobs()`), xUnit + Moq + FluentAssertions, React (CRA) + Jest.

**Spec:** `docs/superpowers/specs/2026-12-11-kb-smartsupp-learning-loop-design.md`

## Global Constraints

- Job name `knowledge-base-smartsupp-learning`, category `RecurringJobCategory.Content`, cron `0 2 * * 0` (Sunday 02:00 Europe/Prague), `DefaultIsEnabled = true`, honours `IRecurringJobStatusChecker`.
- Settle delay 24 h by `LastMessageAt`, **status is not a gate** (Open/Resolved/Pending all qualify).
- `SourcePath = "smartsupp/{conversationId}"`, `Filename = "Smartsupp {yyyy-MM-dd} {conversationId}.txt"` (date = LastMessageAt), `ContentType = "text/plain"`, `DocumentType = Conversation`.
- Transcript first line: `Konverzace Smartsupp {conversationId} ({yyyy-MM-dd})` — guarantees a unique `ContentHash`. No contact name / e-mail / phone anywhere in the transcript.
- `MaxConversationsPerRun` 300 (every outcome counts toward it: indexed, skipped, unchanged, empty and failed, because each costs a conversation load), newest `LastMessageAt` first.
- Relevance model `claude-haiku-5-5`; prompt in Czech, answer `ANO` / `NE`.
- Manual uploads are never filtered (`ApplyRelevanceFilter` defaults to `false`).
- New options nested in `KnowledgeBaseOptions` as `SmartsuppLearning` (config `KnowledgeBase:SmartsuppLearning`).
- DTO/contract classes are classes, not records (CLAUDE.md). Domain-internal refs may be records.
- Process-doc rule: same PR updates `docs/processes/` and runs `python3 scripts/process-docs/check.py index`.
- Validation: `dotnet build`, `dotnet format`, `CI=false npm run build`, `npm run lint`; tests via `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~<Class>"` after `dotnet build backend/test/Anela.Heblo.Tests`. FE tests via `npx react-scripts test --watchAll=false <path>` (not `npx jest`).

## Review Focus

1. **A `failed` or stale `processing` smartsupp document** must not block the chat forever: the job deletes it and retries (hash dedup would otherwise swallow it). → Task 3 test `ExecuteAsync_DeletesStuckDocument_AndRetries` (theory over the failed and processing statuses).
2. **A chat with new messages after indexing** must replace the old document (identity by `SourcePath`), and an unchanged one must cost no LLM call but still consume the cap (it stays a candidate on later runs, so it must bound the run). → Task 3 `ExecuteAsync_DuplicateResults_CountTowardCap`.
3. **Two short chats with identical text** must not collide on the global unique `ContentHash`. → Task 1 `BuildTranscriptAsync_StartsWithHeaderContainingConversationId`.
4. **One conversation throwing** must not stop the run. → Task 3 `ExecuteAsync_ContinuesAfterFailure`.
5. **Unparseable model answer** from the filter is treated as advice (index rather than lose knowledge); an exception propagates (document `failed`, retried next run). → Task 2 `IsAdviceAsync_UnexpectedAnswer_ReturnsTrue`.

---

### Task 1: Smartsupp conversation export contract

**Files:**
- Create: `backend/src/Anela.Heblo.Application/Features/Smartsupp/Contracts/ISmartsuppConversationExportSource.cs`
- Create: `backend/src/Anela.Heblo.Application/Features/Smartsupp/Infrastructure/SmartsuppConversationExportSource.cs`
- Modify: `backend/src/Anela.Heblo.Domain/Features/Smartsupp/ISmartsuppRepository.cs` (add method + record `SettledConversationRef`)
- Modify: `backend/src/Anela.Heblo.Persistence/Smartsupp/SmartsuppRepository.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/Smartsupp/SmartsuppModule.cs` (register `AddScoped<ISmartsuppConversationExportSource, SmartsuppConversationExportSource>()`)
- Modify: `docs/processes/sync-smartsupp-webhooks.md` (it owns SmartsuppModule / Domain / Persistence Smartsupp paths: add one line under a "Read by" note that KnowledgeBase's learning job reads settled conversations via this contract; bump `verified_at`)
- Test: `backend/test/Anela.Heblo.Tests/Features/Smartsupp/SmartsuppConversationExportSourceTests.cs`
- Test: `backend/test/Anela.Heblo.Tests/Features/Smartsupp/SmartsuppRepositorySettledConversationsTests.cs` (InMemory `ApplicationDbContext`, follow `SmartsuppRepositoryContactConversationsTests.cs` setup)

**Interfaces:**
- Produces (Domain): `public sealed record SettledConversationRef(string Id, DateTime LastMessageAt);` and `Task<List<SettledConversationRef>> ListSettledConversationRefsAsync(DateTime lastMessageBeforeUtc, CancellationToken cancellationToken);` — `LastMessageAt != null && LastMessageAt <= cutoff`, any status, `AsNoTracking`, ordered by `LastMessageAt` ascending.
- Produces (contract):
  ```csharp
  public interface ISmartsuppConversationExportSource
  {
      Task<IReadOnlyList<SmartsuppSettledConversation>> ListSettledConversationsAsync(DateTime lastMessageBeforeUtc, CancellationToken cancellationToken);
      /// Null when the conversation is unknown or has no message with text.
      Task<string?> BuildTranscriptAsync(string conversationId, CancellationToken cancellationToken);
  }
  public class SmartsuppSettledConversation { public string ConversationId { get; set; } = ""; public DateTime LastMessageAt { get; set; } }
  ```
- Implementation uses `ISmartsuppRepository.GetConversationAsync` (includes Messages) and `ConversationTranscriptBuilder.Build(messages)`; returns `null` when `Build` is empty; otherwise `$"Konverzace Smartsupp {id} ({lastMessageAt:yyyy-MM-dd})\n{body}"` (`LastMessageAt ?? CreatedAt`, invariant culture).

- [ ] **Step 1: Write failing tests**
  - Repository: `ListSettledConversationRefsAsync_ReturnsOnlyConversationsQuietBeforeCutoff_AnyStatus` (seed Open/Resolved/Pending older than cutoff + one newer + one with null `LastMessageAt`; expect the three old ones, ascending).
  - Export source (mock `ISmartsuppRepository`): `BuildTranscriptAsync_StartsWithHeaderContainingConversationId` (first line `Konverzace Smartsupp c-1 (2026-11-02)`, then `Zákazník: …` / `Agent: …` lines); `BuildTranscriptAsync_DoesNotContainContactNameOrEmail` (conversation with `ContactName = "Jana Nováková"`, `ContactEmail = "jana@example.cz"` → neither substring present); `BuildTranscriptAsync_ReturnsNull_WhenNoTextMessages`; `BuildTranscriptAsync_ReturnsNull_WhenConversationUnknown`; `ListSettledConversationsAsync_MapsRefs`.
- [ ] **Step 2: Build test project and run** `--filter "FullyQualifiedName~SmartsuppConversationExportSource|FullyQualifiedName~SmartsuppRepositorySettledConversations"` → FAIL (types missing).
- [ ] **Step 3: Implement** the record, repository method, contract, `internal sealed class SmartsuppConversationExportSource`, DI registration. Mind the global DateTime converter (Kind=Unspecified on read): compare against `DateTime.UtcNow`-derived cutoff without `Kind` checks.
- [ ] **Step 4: Run the tests** → PASS. Also run `--filter "FullyQualifiedName~ConversationTranscriptBuilder"` → PASS (unchanged).
- [ ] **Step 5: Update `sync-smartsupp-webhooks.md`, run `python3 scripts/process-docs/check.py index`, commit** `feat: add Smartsupp conversation export contract for KB learning`.

### Task 2: `Skipped` status and relevance filter in the indexing pipeline

**Files:**
- Modify: `backend/src/Anela.Heblo.Domain/Features/KnowledgeBase/KnowledgeBaseDocument.cs` (`DocumentStatus.Skipped` appended after `Failed`; string column, no migration)
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/IConversationRelevanceFilter.cs`, `ConversationRelevanceFilter.cs`
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/SmartsuppLearningOptions.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/KnowledgeBaseOptions.cs` (`public SmartsuppLearningOptions SmartsuppLearning { get; set; } = new();`)
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/IDocumentIndexingService.cs`, `DocumentIndexingService.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/UseCases/IndexDocument/IndexDocumentRequest.cs`, `IndexDocumentHandler.cs`
- Modify: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/KnowledgeBaseModule.cs` (register `IConversationRelevanceFilter`)
- Test: `backend/test/Anela.Heblo.Tests/KnowledgeBase/Services/ConversationRelevanceFilterTests.cs`, extend `DocumentIndexingServiceTests.cs`, `IndexDocumentHandlerTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public class SmartsuppLearningOptions
  {
      public int SettleDelayHours { get; set; } = 24;
      public int MaxConversationsPerRun { get; set; } = 300;
      public string RelevanceModel { get; set; } = "claude-haiku-5-5";
      public string RelevancePrompt { get; set; } = /* Czech default, see below */;
  }
  public interface IConversationRelevanceFilter { Task<bool> IsAdviceAsync(string transcript, CancellationToken ct = default); }
  ```
  `IDocumentIndexingService.IndexChunksAsync(byte[] content, string contentType, KnowledgeBaseDocument document, bool applyRelevanceFilter = false, CancellationToken ct = default)` — **check all callers/mocks** and keep `ct` passed by name where needed.
  `IndexDocumentRequest.ApplyRelevanceFilter` (`bool`, default `false`), passed through by `IndexDocumentHandler`.
- Behaviour: after extract + `_preprocessor.Clean`, if `applyRelevanceFilter` and `!await filter.IsAdviceAsync(text)` → `document.Status = Skipped`, `IndexedAt = UtcNow`, no strategy call, no chunks.
- Filter: default `IChatClient`, `ChatOptions { ModelId = RelevanceModel }`, single user message `RelevancePrompt + "\n" + transcript`. Answer's first word (letters only), upper-cased: exactly `NE` → `false`; anything else → `true`. Exceptions propagate.
- Default `RelevancePrompt` (exact copy):
  `"Posuď přepis zákaznického chatu e-shopu s přírodní kosmetikou. Odpověz jediným slovem ANO, pokud chat obsahuje radu nebo informaci o péči o pleť či vlasy, o produktech, jejich složení, použití nebo účincích. Odpověz NE, pokud jde jen o doručení, stav objednávky, platbu, fakturu, reklamaci zásilky, pozdrav bez obsahu nebo jinou logistiku."`

- [ ] **Step 1: Write failing tests**
  - `ConversationRelevanceFilterTests`: `IsAdviceAsync_AnswerNe_ReturnsFalse` ("NE"), `IsAdviceAsync_AnswerAno_ReturnsTrue` ("ANO."), `IsAdviceAsync_UnexpectedAnswer_ReturnsTrue` ("Možná"), `IsAdviceAsync_UsesConfiguredModel` (captured `ChatOptions.ModelId == "claude-haiku-5-5"`), `IsAdviceAsync_ClientThrows_Propagates`.
  - `DocumentIndexingServiceTests`: `IndexChunksAsync_FilterSaysNoAdvice_SetsSkipped_AndCreatesNoChunks` (strategy and `AddChunksAsync` never called), `IndexChunksAsync_FilterSaysAdvice_IndexesNormally`, `IndexChunksAsync_FilterFlagFalse_NeverCallsFilter`.
  - `IndexDocumentHandlerTests`: `Handle_PassesApplyRelevanceFilterToIndexingService`.
  - `KnowledgeBaseOptionsTests`: `SmartsuppLearning_Defaults` (24, 300, `claude-haiku-5-5`, prompt non-empty).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~ConversationRelevanceFilter|FullyQualifiedName~DocumentIndexingService|FullyQualifiedName~IndexDocumentHandler|FullyQualifiedName~KnowledgeBaseOptions"` → FAIL.
- [ ] **Step 3: Implement** per Interfaces. Update existing mocks of `IndexChunksAsync` in tests to the new signature.
- [ ] **Step 4: Run** the same filter plus `FullyQualifiedName~KnowledgeBase` → PASS.
- [ ] **Step 5: Commit** `feat: add relevance filter and Skipped status to KB indexing`.

### Task 3: Weekly learning job, retire SharePoint conversations inbox, process docs

**Files:**
- Create: `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Infrastructure/Jobs/KnowledgeBaseSmartsuppLearningJob.cs`
- Modify: `backend/src/Anela.Heblo.Domain/Features/KnowledgeBase/IKnowledgeBaseRepository.cs` (+ record `KnowledgeBaseDocumentRef`), `backend/src/Anela.Heblo.Persistence/KnowledgeBase/KnowledgeBaseRepository.cs`
- Modify: `backend/src/Anela.Heblo.API/appsettings.json` — delete the `/KnowledgeBase/Conversations/Inbox` entry from `KnowledgeBase:OneDriveFolderMappings` (Documents entry stays); add `"SmartsuppLearning": {}` only if other KB keys are listed there (otherwise rely on class defaults).
- Create: `docs/processes/job-knowledge-base-smartsupp-learning.md` (from `docs/processes/_TEMPLATE.md`; `owns:` the job file, the relevance filter files, `SmartsuppLearningOptions.cs`, `Features/Smartsupp/Contracts/ISmartsuppConversationExportSource.cs`, `Features/Smartsupp/Infrastructure/SmartsuppConversationExportSource.cs`). Include in *Known quirks*: the prod config-array override check from the spec, and that an unchanged-but-touched chat is rebuilt (no LLM) every run.
- Modify: `docs/processes/job-knowledge-base-ingestion.md` (Conversations inbox removed from repo config; `skipped` status; relevance flag), `docs/processes/module-knowledge-base.md` (Processes list + feeding the store), then `python3 scripts/process-docs/check.py index`.
- Test: `backend/test/Anela.Heblo.Tests/KnowledgeBase/Infrastructure/KnowledgeBaseSmartsuppLearningJobTests.cs`, `backend/test/Anela.Heblo.Tests/KnowledgeBase/KnowledgeBaseRepositorySourcePrefixTests.cs` (InMemory)

**Interfaces:**
- Consumes: `ISmartsuppConversationExportSource` (Task 1), `IndexDocumentRequest.ApplyRelevanceFilter`, `DocumentStatus.Skipped`, `KnowledgeBaseOptions.SmartsuppLearning` (Task 2).
- Produces: `public sealed record KnowledgeBaseDocumentRef(Guid Id, string SourcePath, DocumentStatus Status, DateTime CreatedAt);` and `Task<List<KnowledgeBaseDocumentRef>> GetDocumentRefsBySourcePathPrefixAsync(string prefix, CancellationToken ct = default);` (`AsNoTracking`, `StartsWith`).
- Job constructor: `(ISmartsuppConversationExportSource, IMediator, IRecurringJobStatusChecker, IKnowledgeBaseRepository, IOptions<KnowledgeBaseOptions>, TimeProvider?/clock as used elsewhere in jobs — else DateTime.UtcNow, ILogger<KnowledgeBaseSmartsuppLearningJob>)`.

**Algorithm** (in `ExecuteAsync`):
1. Disabled → log and return.
2. `cutoff = UtcNow - SettleDelayHours`; `settled = ListSettledConversationsAsync(cutoff)`; `docs = GetDocumentRefsBySourcePathPrefixAsync("smartsupp/")` → dictionary by SourcePath.
3. Candidate when: no doc; or doc `Status` is `Failed` or `Processing`; or `doc.CreatedAt < conv.LastMessageAt`. Sort descending by `LastMessageAt` (newest first).
4. For each candidate until `processedCount == MaxConversationsPerRun` (`processedCount` = indexed + skipped + unchanged + empty + failed): in a try/catch per conversation —
   `transcript = BuildTranscriptAsync(id)`; null → store a `Skipped` marker document for `smartsupp/{id}` (replacing any existing one, so the chat isn't loaded again until a new message arrives), `empty++`, continue.
   If doc is `Failed`/`Processing` → `DeleteDocumentAsync(doc.Id)`.
   Send `IndexDocumentRequest { Filename, SourcePath, ContentType = "text/plain", Content = UTF8(transcript), DocumentType = Conversation, ApplyRelevanceFilter = true }`.
   `WasDuplicate` → `unchanged++`; else `indexed++` / `skipped++` by `response.Status`. Exception → `failed++`, log error with conversation id, continue (`OperationCanceledException` when `ct.IsCancellationRequested` rethrows).
5. Log `Candidates / Indexed / Skipped / Unchanged / Empty / Failed / CapReached`.

- [ ] **Step 1: Write failing tests** (mock contract, mediator, repo, status checker):
  `ExecuteAsync_Disabled_DoesNothing`; `ExecuteAsync_SendsNewSettledConversation_WithFilterFlagAndSmartsuppIdentity` (asserts SourcePath `smartsupp/c-1`, filename `Smartsupp 2026-11-02 c-1.txt`, `DocumentType.Conversation`, `ApplyRelevanceFilter == true`, content = UTF-8 transcript); `ExecuteAsync_UsesSettleDelayCutoff` (cutoff = now − 24 h ± 1 min); `ExecuteAsync_SkipsConversation_WhenIndexedDocIsNewerThanLastMessage`; `ExecuteAsync_ResendsConversation_WhenLastMessageAfterDocCreated`; `ExecuteAsync_DeletesStuckDocument_AndRetries` (theory: `Failed`, `Processing`); `ExecuteAsync_NullTranscript_SendsNothing_AndRecordsSkippedMarker`; `ExecuteAsync_EmptyMarkerNewerThanLastMessage_IsNotLoadedAgain`; `ExecuteAsync_EmptyResults_CountTowardCap`; `ExecuteAsync_StopsAtCap` (cap 2, 3 candidates → 2 sends); `ExecuteAsync_DuplicateResults_CountTowardCap`; `ExecuteAsync_ContinuesAfterFailure`; `Metadata_HasExpectedNameCronAndCategory` (`knowledge-base-smartsupp-learning`, `0 2 * * 0`, Content, enabled).
  Repository: `GetDocumentRefsBySourcePathPrefixAsync_ReturnsOnlyMatchingPrefix`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~KnowledgeBaseSmartsuppLearningJob|FullyQualifiedName~KnowledgeBaseRepositorySourcePrefix"` → FAIL.
- [ ] **Step 3: Implement** record, repository method, job (keep `ExecuteAsync` < 50 lines: extract candidate selection and per-conversation processing into private methods), appsettings change.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~KnowledgeBaseIngestionJob` → PASS. Run `dotnet build` (whole solution) — the API must still start-validate `OneDriveFolderMappings` `[MinLength(1)]` with one mapping.
- [ ] **Step 5: Write/updated process docs, run `python3 scripts/process-docs/check.py index`** → no errors.
- [ ] **Step 6: Commit** `feat: weekly KB learning job from Smartsupp conversations`.

### Task 4: Frontend — show and filter `skipped`

**Files:**
- Modify: `frontend/src/components/knowledge-base/KnowledgeBaseDocumentsTab.tsx` (badge colour `skipped: 'bg-gray-100 text-gray-600 dark:bg-graphite-surface-2 dark:text-graphite-muted'`; filter `<option value="skipped">Přeskočeno</option>` after "Selhalo")
- Test: `frontend/src/components/knowledge-base/__tests__/KnowledgeBaseDocumentsTab.test.tsx`

- [ ] **Step 1: Write failing test** `offers a "Přeskočeno" status filter that requests statusFilter=skipped` (select the option → hook called with `statusFilter: 'skipped'`, following the existing filter test in that file).
- [ ] **Step 2: Run** `cd frontend && npx react-scripts test --watchAll=false src/components/knowledge-base/__tests__/KnowledgeBaseDocumentsTab.test.tsx` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the test → PASS; `CI=false npm run build` and `npm run lint` → clean.
- [ ] **Step 5: Commit** `feat: show skipped KB documents in Dokumenty tab`.

### Task 5: Final validation

- [ ] `dotnet build` + `dotnet format --verify-no-changes` (run `dotnet format` if needed and commit).
- [ ] `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~KnowledgeBase|FullyQualifiedName~Smartsupp"` → all PASS.
- [ ] `python3 scripts/process-docs/check.py index` → clean.
- [ ] Commit any formatting fixes: `chore: format`.
