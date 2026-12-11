# Knowledge base learning loop from Smartsupp chats — design

Date: 2026-12-11 · Status: draft for approval (builder check done)

## Intent and why

The knowledge base ("Poradenství (KB)") was filled once from exported Smartsupp chat logs and has
not learned anything since. Customer-care advice given after that export is invisible to it: in
the 2026-12-11 meeting with Barbora Ocmanková, an eczema case she had handled in the last six
months could not be found by Heblo. Because the same knowledge base is the fact source for
Smartsupp draft replies, articles and leaflets, all of them are stuck on the old snapshot.

Goal: a recurring, fully automatic loop that takes new customer chats Heblo already has and adds
the ones containing advice to the knowledge base, so it keeps learning without anyone exporting
or approving anything.

## Facts this builds on

- Heblo mirrors **every** Smartsupp chat through the account webhook (`sync-smartsupp-webhooks`)
  since May 2026 — regardless of whether an agent replied in Heblo or in Smartsupp directly.
  Tables `SmartsuppConversations` / `SmartsuppMessages`. Gaps only from webhooks never delivered
  or failed and not replayed within 7 days; accepted.
- The KB indexing pipeline (`job-knowledge-base-ingestion`, `IndexDocumentRequest` →
  `IndexDocumentHandler`) already handles `DocumentType.Conversation`: topic split by Claude,
  embedding, chunks, hash dedup, and identity-based replacement (by `SourcePath` when there is no
  Graph identity).
- `ConversationTranscriptBuilder` (Smartsupp, `GenerateDraftReply`) already renders messages as
  `Zákazník:` / `Agent:` / `Bot:` lines, dropping system events.

## Goals

- Weekly (night) job that indexes closed Smartsupp conversations from Heblo's own tables.
- Automatic relevance filter: only chats with skin-care / product advice get indexed; logistics,
  invoices, order status, empty or greeting-only chats are skipped.
- A chat that is reopened and continues is re-indexed and replaces its previous version.
- Every decision is visible on `/knowledge-base` → Dokumenty (indexed / skipped / failed).
- What agents actually sent is what gets learned — including sent AI drafts, edited or not
  (decided: sending a draft is a human approval; edits carry improved wording forward).

## Non-goals

- Backfilling the months between the original export and May 2026 (decided: not relevant).
- Product-level notes/recommendations editor (the other topic from the meeting) — separate
  project.
- Changing how KB answers are generated or ranked.
- The Documents (internal files) SharePoint inbox stays as it is.
- Manual upload with "Konverzace" stays available.

## Anti-goals (failure even if it "works")

- Logistics chats ("kde je můj balík") flooding the knowledge base and crowding out advice.
- Customer identity (name, e-mail, phone from contact fields) embedded into the KB.
- The weekly run blocking the single Hangfire worker during working hours (prints were delayed
  12–15 min by a slow job before).
- Any human review step being required for the loop to progress.

## Approaches considered

| | Approach | Trade-off |
|---|---|---|
| **A (chosen)** | Weekly job in the KnowledgeBase module reads closed conversations via a Smartsupp contract, renders transcripts, runs them through the existing pipeline with identity `smartsupp/{conversationId}` | Scheduled, night-time, reuses pipeline; needs a contract, transcript builder, filter, job |
| B | Index on each `conversation.closed` webhook | Fresh in minutes, but reopened chats churn and LLM work hits the single worker in daytime; user wants a schedule |
| C | Write chats as files to the SharePoint Conversations inbox, keep old job | Least new code, but keeps the folder the user wants gone and adds a pointless round-trip |

Picked: **A**, by the user.

## Design

### Flow (weekly)

1. Hangfire recurring job `knowledge-base-smartsupp-learning` (category Content), cron weekly at
   night (my call: Sunday 02:00 Europe/Prague), `DefaultIsEnabled = true`, honours the
   enabled/disabled switch like every `IRecurringJob`.
   **Enabled by default (decided):** the capped weekly run is the intended steady state from
   the first deploy. The catch-up cron only speeds up the backlog and is not a precondition.
2. Ask the Smartsupp module (new contract, below) for **settled** conversations: no new message
   for at least the settle delay (my call: 24 h, by `LastMessageAt`), **whatever their status**.
   Smartsupp has no "closed" status in Heblo (`Open`/`Resolved`/`Pending`), and chats left
   `Open` or `Pending` still carry advice, so status is not used as the gate. A later message
   makes the chat a candidate again (step 3 replaces the old version).
   Candidate selection needs **no watermark** (my call): a settled conversation is a candidate
   when there is no KB document with `SourcePath = smartsupp/{id}`, or that document is older
   than the conversation's `LastMessageAt`, or it is `failed`. This also makes "delete a skipped
   document" a working manual override, at any age.
3. For each conversation, build the transcript (see Transcript). Send it as
   `IndexDocumentRequest { DocumentType = Conversation, SourcePath = "smartsupp/{id}",
   Filename = "Smartsupp {date} {id}.txt", ContentType = text/plain }`.
   - Same hash as an existing `indexed`/`skipped` row → nothing happens.
   - An existing **`failed`** document for that conversation is deleted by the job first and
     the chat is retried (my call: retried every run, no attempt cap; repeated failures show in
     the run log). Today's handler treats any hash match — including `failed` — as done, so
     without this a chat that failed once (e.g. an API timeout) would stay failed forever.
   - Same `SourcePath` but different hash → chat continued; old document deleted, re-processed.
     **Decided:** the old version is deleted before the new one is judged. A `skipped` result
     judged the whole transcript, earlier messages included. A `failed` result leaves the chat
     without chunks until the next run retries it. That gap is accepted rather than changing the
     shared replace-on-identity logic of the indexing handler.
4. Relevance filter runs in the Conversation indexing path, **before** the topic split, only when
   the request carries a flag the new job sets (my call: manual "Konverzace" uploads are not
   filtered — a multi-chat export must not be skipped as a whole). A cheap model (`claude-haiku-5-5`) answers advice / no-advice for the cleaned transcript.
   No-advice → document saved with new status `skipped`, no chunks, no embedding cost.
   **Fail-open on an unclear verdict (decided):** only an answer whose first word is exactly `NE` skips the
   chat; any other answer indexes it, because losing a piece of advice costs more than indexing
   one logistics chat. A model *error* (exception) does not index — the document ends `failed`
   and the job retries it next run.
5. Run summary logged: candidates, indexed, skipped, unchanged, failed. One failing conversation
   does not stop the run.

### Transcript

- Reuse `ConversationTranscriptBuilder.Build` logic (move it to a place both modules may use, or
  expose rendering through the Smartsupp contract — builder's call, respecting module
  boundaries in `development_guidelines.md`).
- Header line with the conversation id and closed date, so two conversations with identical
  text never share a `ContentHash` (the hash is globally unique; without this, identical short
  chats would steal each other's `SourcePath`).
- No contact name, e-mail or phone in the transcript. E-mails and 9-digit phone numbers typed
  into messages are masked (`[e-mail]` / `[telefon]`, any digit grouping with spaces, dots or
  dashes). Postal addresses typed in their common forms are masked as `[adresa]`: a street with a
  `12/3` house number, `ul. Street 8`, `Street 15, Town` and a postcode + town (`602 00 Brno`).
  Detection is a heuristic, not NER: a street with a plain house number and no town or `ul.`
  prefix, and personal names on their own, pass through.
- Existing `PreprocessorPatterns` (welcome/offline boilerplate) still apply.
- Attachments are not indexed. Attachment-only messages (empty text) are already dropped by the
  builder; a message with text + attachment keeps its text only.

### New status `skipped`

- `DocumentStatus.Skipped`, stored lower-case like the others (string column — verify no
  migration needed).
- Dokumenty tab status filter gains "skipped" (FE + API filter values). Skipped documents are
  never returned by search (they have no chunks).
- Deleting a skipped document makes the next run re-evaluate the chat — the manual override if
  the filter got one wrong.

### Retire the SharePoint Conversations inbox

- Remove the `/KnowledgeBase/Conversations/Inbox` mapping from `OneDriveFolderMappings` config.
  Intended to end SharePoint conversation ingestion completely (user decision): every chat now
  comes from Heblo's own Smartsupp mirror. A conversation from another source can still be
  added by hand via upload with "Konverzace".
  The Documents mapping stays. Existing indexed conversation documents are untouched.
- **Deployment check:** .NET config merges arrays index-wise, so a production override of
  `KnowledgeBase:OneDriveFolderMappings:1:*` (App Settings or Key Vault) would leave a partial
  second mapping behind. Before release, confirm no such override exists in `heblo` / `kv-heblo-prod`
  (could not be checked during design).

### Run-size cap

- Unknown volume (prod counts not checked). Config `MaxConversationsPerRun` (my call: 300) so a
  first run over everything since May cannot hold the single worker for hours; the remainder is
  picked up by later runs. Newest first.

### Configuration (new section or `KnowledgeBase:SmartsuppLearning`)

`Enabled`-by-job-switch, `SettleDelayHours` (24), `MaxConversationsPerRun` (300),
`RelevanceModel` (`claude-haiku-5-5`), `RelevancePrompt` (Czech, in options class like the other
prompts).

## Documentation

- New process doc `docs/processes/job-knowledge-base-smartsupp-learning.md`; update
  `job-knowledge-base-ingestion.md` (Conversations inbox removed, `skipped` status) and
  `module-knowledge-base.md`; run `python3 scripts/process-docs/check.py index`.

## Left to the builder

- Exact contract shape and where the transcript rendering lives.
- Wording of the relevance prompt (must be Czech, strict "only advice about skin, products,
  ingredients, usage counts").
- Tests: transcript builder, filter decisions (mocked chat client), job orchestration, hash /
  identity behaviour for continued chats.
