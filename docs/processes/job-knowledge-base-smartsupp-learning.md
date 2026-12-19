---
process: job-knowledge-base-smartsupp-learning
kind: job
module: knowledge-base
summary: Weekly, feeds settled Smartsupp customer chats from the Heblo database into the knowledge base, keeping only chats that contain skincare or product advice.
owns:
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Infrastructure/Jobs/KnowledgeBaseSmartsuppLearningJob.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/ConversationRelevanceFilter.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/IConversationRelevanceFilter.cs
  - backend/src/Anela.Heblo.Application/Features/KnowledgeBase/SmartsuppLearningOptions.cs
  - backend/src/Anela.Heblo.Application/Features/Smartsupp/Contracts/ISmartsuppConversationExportSource.cs
  - backend/src/Anela.Heblo.Application/Features/Smartsupp/Infrastructure/SmartsuppConversationExportSource.cs
  - backend/src/Anela.Heblo.Application/Features/Smartsupp/Infrastructure/TranscriptPiiMasker.cs
verified_at: "9de4c8bea"
related: [job-knowledge-base-ingestion, flow-knowledge-base-ask]
---

# Knowledge base learning from Smartsupp chats

## Purpose
Lets the knowledge base learn from what customer care has already told customers. Instead of
staff exporting chat transcripts into a SharePoint folder by hand, a weekly job reads Smartsupp
conversations that Heblo already stores, drops chats that are only logistics (delivery, payment,
invoices) and indexes the rest as `Conversation` documents. The result is searched by
`flow-knowledge-base-ask` and feeds Smartsupp draft replies.

## Trigger
- Hangfire recurring job **`knowledge-base-smartsupp-learning`** (category Content, display name
  "Knowledge Base Smartsupp Learning"), cron **`0 2 * * 0`** (Sunday 02:00, Europe/Prague),
  `DefaultIsEnabled = true`. Can be disabled or triggered by hand on the Recurring Jobs admin
  page; when disabled the run logs "is disabled. Skipping." and does nothing.

## Data flow
Source: Smartsupp conversations and messages already stored in the Heblo database (read through
the Smartsupp-owned contract `ISmartsuppConversationExportSource`) → target:
`public."KnowledgeBaseDocuments"` / `"KnowledgeBaseChunks"`.

1. `cutoff = now (UTC) - SettleDelayHours`. List conversations whose **last activity** is at or
   before the cutoff. Last activity = `CreatedAt` of the newest stored `SmartsuppMessages` row of the
   conversation, falling back to `SmartsuppConversations.LastMessageAt` only when the conversation
   has no stored message (`SmartsuppRepository.ListSettledConversationRefsAsync`, one correlated
   `MAX` per conversation). The job sorts them newest first, so recent chats are always handled
   and the backlog drains as capacity allows. An empty list logs a **Warning**
   ("found no settled conversations"), the only line of a no-op run that prod logs keep.
2. Load all existing documents whose `SourcePath` starts with `smartsupp/` (id, path, status,
   created time).
3. A conversation is a **candidate** when: no document exists for `smartsupp/{conversationId}`;
   or that document is `failed` or `processing`; or the document's `CreatedAt` is before the
   conversation's last activity from step 1 (the chat continued after it was indexed).
4. For each candidate, in order, until `MaxConversationsPerRun` conversations have been processed
   (every outcome counts: indexed, skipped, unchanged, empty, failed), or 5 conversations in a row fail (breaker: warning logged,
   run stops). Each conversation runs in its own DI scope, so a failed save cannot poison later
   ones:
   1. Build the transcript (`BuildTranscriptAsync`; structured contact fields left out, e-mails and 9-digit phone numbers typed into messages masked as `[e-mail]` / `[telefon]`; phone digits may be grouped any way with single spaces, dots or dashes, optional `+420`/`+421`/`00` prefix; postal addresses masked as `[adresa]` when written as a street with a `12/3` house number, `ul. Street 8`, `Street 15, Town` or a postcode + town like `602 00 Brno`; a street with a plain house number and no town or `ul.` prefix, and personal names on their own, pass through). `null`
      (unknown or no text) is counted as empty and nothing is sent. Instead the job deletes any
      existing `smartsupp/{id}` document and stores a chunkless **`skipped` marker** document
      (same filename/`SourcePath`, `CreatedAt = IndexedAt = now`, content hash derived from the
      `SourcePath`), so the chat is not a candidate again until it gets a newer message. Indexing
      that newer version replaces the marker through the normal `SourcePath` identity match.
   2. A `failed` / `processing` document is deleted first.
   3. Send `IndexDocumentRequest` (`SourcePath = smartsupp/{conversationId}`, `Filename =
      Smartsupp {yyyy-MM-dd of last message} {conversationId}.txt`, `text/plain`, UTF-8 bytes,
      `DocumentType = Conversation`, `ApplyRelevanceFilter = true`) through the normal indexing
      pipeline (see `job-knowledge-base-ingestion`).
   4. Result `WasDuplicate` is counted as unchanged; otherwise status `indexed` or `skipped` is
      counted. All of them count toward the cap.
   5. An exception is logged with the conversation id, counted as failed (counts toward the cap and the failure streak; a success or empty result
      resets the streak) and the run continues (cancellation of the job is rethrown).
5. Log `Candidates / Indexed / Skipped / Unchanged / Empty / Failed / CapReached`.

## Logic & formulas
- **Relevance filter** (`ConversationRelevanceFilter`): after the transcript is cleaned, one
  Claude call (`SmartsuppLearning:RelevanceModel`) with `RelevancePrompt` + newline + transcript.
  Only an answer whose first word (letters only, case-insensitive) is exactly `NE` means "no advice";
  anything else, including words that merely start with "ne" (`Nevím`, `Nelze určit`, `Nejisté`), is
  treated as advice. Output is limited to 5 tokens, the transcript is clipped to its first 20,000 characters, and
  leading non-letters (`**NE**`, `„NE“`) are ignored before the first word is taken. A "no" marks the document `skipped` with `IndexedAt` set and creates no
  chunks, so it is not re-judged until the chat gets a newer message.
- The filter is applied only when `ApplyRelevanceFilter` is true; this job is the only caller
  that sets it. Manual uploads and the SharePoint inbox never filter.
- Idempotency: the transcript hash is the document identity check. A re-run on an unchanged chat
  produces identical bytes, so the indexing handler returns `WasDuplicate` without any LLM call.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `KnowledgeBase:SmartsuppLearning:SettleDelayHours` | 24 | A chat is considered finished this long after its last message |
| `KnowledgeBase:SmartsuppLearning:MaxConversationsPerRun` | 300 | Cap on conversations processed per run (indexed + skipped + unchanged + empty + failed) (must be > 0, else the run logs an error and does nothing; `SettleDelayHours` must be >= 0) (bounds LLM spend; the backlog drains over several weeks) |
| `KnowledgeBase:SmartsuppLearning:RelevanceModel` | `claude-haiku-5-5` | Model for the yes/no relevance call |
| `KnowledgeBase:SmartsuppLearning:RelevancePrompt` | Czech ANO/NE prompt (class default) | Question asked about each transcript |

Not set in repo `appsettings.json`; class defaults apply.

## Runtime facts
- **`SmartsuppConversations.LastMessageAt` is NULL in prod** (verified 2026-12-11: all 100 newest
  of 1,118 Resolved conversations and both Open ones; `CreatedAt`/`UpdatedAt` filled). Until the
  fix that derives last activity from the newest stored message, the job selected **zero**
  candidates and every run "Succeeded" in well under a second (Hangfire #187802, 322 ms) with no
  `smartsupp/*` document created. Which side loses the value (webhook payloads without
  `last_message_at`, or a later event overwriting it with null) was not determined; the upsert
  now keeps a stored value (see `sync-smartsupp-webhooks`).
- Prod logs keep only Warning+, so the `{JobName} complete. Candidates: …` Information line is
  not in App Insights. Judge a run by the KB documents it created, or by the empty-source Warning.
- 2026-12-11: prod cron set to nightly `0 2 * * *` by hand for the catch-up (stored in the DB).

## Known quirks
- **Before first release:** confirm no `KnowledgeBase:OneDriveFolderMappings:1:*` override exists in
  prod App Settings (`heblo`) or `kv-heblo-prod`.
- **No Hangfire auto-retry** (`[AutomaticRetry(Attempts = 0)]`): a failed run waits for next Sunday
  rather than re-running and re-spending LLM calls.
- **Duplicate `smartsupp/{id}` document rows** are tolerated; the newest `CreatedAt` wins.
- **Check the prod config arrays after deploy.** The Conversations inbox mapping was removed from
  repo `appsettings.json`, but the .NET config binder merges arrays index-wise: a Key Vault or
  App Setting override of `KnowledgeBase:OneDriveFolderMappings` can still carry the old
  Conversations entry, which would keep the SharePoint conversations inbox polled. Verify the
  effective mappings in prod and remove the stale entry there if present.
- **An unchanged-but-touched chat is rebuilt every run.** When a chat's last-message time moves
  past the document's `CreatedAt` without the transcript text changing, it is a candidate again:
  the transcript is rebuilt and sent, hashes identically, and returns `WasDuplicate` (no LLM
  call). It stays a candidate on every later run because `CreatedAt` is not refreshed. Each such
  chat counts toward `MaxConversationsPerRun`, so the repeated loads stay bounded per run.
- **A `skipped` chat is never indexed later unless it continues.** Only a newer message re-opens
  it; a wrong "no advice" verdict is not corrected automatically.
- **The first run is a backlog.** Every settled chat since May 2026 is a candidate. A run stops
  after 300 conversations (newest first), so at the weekly cadence the history would take weeks to
  months to drain. One run of 300 takes up to ~1.5–2 h (estimate: ~15–25 s per indexed chat,
  ~2 s per skipped one). Use the catch-up procedure below.

- **A continued chat loses its old version before the new one is judged (decided).** The indexing
  handler deletes the old `indexed` document as soon as a changed transcript arrives for the same
  `SourcePath`. If the new version ends `skipped`, the filter judged the *whole* transcript,
  including the earlier messages, as no advice, so nothing is lost that the filter would have
  kept. If it ends `failed`, the chat has no chunks until the next run retries it (a `failed`
  document is always a candidate). That gap of up to one run is accepted rather than changing
  the shared replace-on-identity logic in `IndexDocumentHandler`.
- **Enabled by default (decided).** The first deploy schedules the weekly run with
  `DefaultIsEnabled = true`. That run is the intended steady state: newest chats first and
  capped at 300 conversations. The catch-up cron below only speeds up the backlog and does not have to
  be set first.
- **Candidate selection ignores `LastMessageAt` when messages exist.** Last activity always
  comes from the stored messages, so the chats since May 2026 are found without a backfill. A
  conversation whose messages were never stored (missed webhook) falls back to
  `LastMessageAt`; with that also NULL it is never a candidate. Tests: Postgres-backed
  `SmartsuppRepositoryLastActivityIntegrationTests` (Category `Integration`, not run in PR CI).
- **Runs on the single Hangfire worker** (`WorkerCount = 1`) and delays other jobs while it runs.

## Catch-up after first release
1. Before the first run, do the config-array check above.
2. On the Recurring Jobs admin page set `knowledge-base-smartsupp-learning` to night-only runs,
   e.g. `0 0,2,4 * * *` (up to ~900 chats per night; add `22` for more). The cron is stored in
   the DB and survives deploys/restarts.
   **Do not schedule it hourly or in working hours**: one run can take ~2 h, the single Hangfire
   worker would queue runs back to back and delay label printing and other daytime jobs.
3. Watch the run summary log line (`Candidates / Indexed / Skipped / Unchanged / Empty / Failed /
   CapReached`). Caught up when `CapReached` is `False` and `Candidates` stays low.
4. Set the cron back to weekly `0 2 * * 0`.
5. If the weekly run still hits the cap regularly, raise
   `KnowledgeBase:SmartsuppLearning:MaxConversationsPerRun`.

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Infrastructure/Jobs/KnowledgeBaseSmartsuppLearningJob.cs` — candidate selection, cap, counters
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/Services/ConversationRelevanceFilter.cs` — ANO/NE judgement
- `backend/src/Anela.Heblo.Application/Features/KnowledgeBase/SmartsuppLearningOptions.cs` — settings and prompt
- `backend/src/Anela.Heblo.Application/Features/Smartsupp/Contracts/ISmartsuppConversationExportSource.cs` — cross-module contract
- `backend/src/Anela.Heblo.Application/Features/Smartsupp/Infrastructure/SmartsuppConversationExportSource.cs` — settled list and transcript builder
- `backend/src/Anela.Heblo.Persistence/KnowledgeBase/KnowledgeBaseRepository.cs` — `GetDocumentRefsBySourcePathPrefixAsync`
