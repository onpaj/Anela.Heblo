# Photobank auto-tag: truncated LLM responses and lost tagging (#4649)

**Goal:** stop `PhotobankAutoTagJob` from permanently stamping photos whose LLM reply was truncated or unparseable.

1. `AutoTagOptions.MaxOutputTokens` (default 8192, `Photobank:AutoTag:MaxOutputTokens`) passed in `ChatOptions.MaxOutputTokens` instead of inheriting the shared client's limit.
2. Log the response `FinishReason` for every batch (warning on `Length`).
3. Parse failure => return before stamping; otherwise stamp only ids present in the parsed results and in the sent batch. An entry with empty `tags` counts as answered (stamped); omitted photos are retried next run.
4. Tests: parse failure stamps nothing; partial results stamp only present ids; MaxOutputTokens in ChatOptions.
5. Update `docs/processes/job-photobank-auto-tag.md`.

Out of scope: production backfill of `LastAutoTaggedAt` (CTO), pagination-offset skip bug (documented pre-existing quirk).
