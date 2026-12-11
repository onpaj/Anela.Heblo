# KB Smartsupp learning job finds zero candidates — fix plan

**Goal:** `knowledge-base-smartsupp-learning` selects real candidates in prod, where
`SmartsuppConversations.LastMessageAt` is NULL on every conversation.

**Decisions**
- Last activity = `MAX(SmartsuppMessages.CreatedAt)` per conversation, falling back to
  `LastMessageAt` when no message is stored. Computed in the existing repository query (correlated
  subquery, served by the `(ConversationId, CreatedAt)` index). No backfill, no migration.
- Conversation upsert keeps a stored `LastMessageAt` when the incoming value is NULL (COALESCE),
  matching the existing ContactName/Email/AvatarUrl handling.
- Job logs a Warning when the settled list is empty (prod keeps Warning+ only).
- Not done: finding out whether webhooks omit `last_message_at` or a later event wipes it.
  Candidate selection no longer depends on it.

## Tasks
1. RED: `SmartsuppRepositoryLastActivityIntegrationTests` (Postgres, `PostgresIntegration`
   collection, schema generated from the EF model for the Smartsupp tables only):
   - settled query uses the newest message, excludes chats whose newest message is after the cutoff
     despite an older `LastMessageAt`, falls back to `LastMessageAt` without messages.
   - upsert with NULL `LastMessageAt` keeps the stored value.
   Check: both fail against the current code.
2. GREEN: change `ListSettledConversationRefsAsync` and the upsert. Check: tests pass.
3. RED/GREEN: job Warning on empty settled list (`KnowledgeBaseSmartsuppLearningJobTests`).
4. Docs: `job-knowledge-base-smartsupp-learning.md`, `sync-smartsupp-webhooks.md`; run
   `scripts/process-docs/check.py index` + `check`.
5. Verify: `dotnet build`, `dotnet format`, tests filtered on `Smartsupp|KnowledgeBase`.
