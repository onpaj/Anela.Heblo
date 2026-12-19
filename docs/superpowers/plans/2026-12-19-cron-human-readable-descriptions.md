# Human-readable CRON descriptions (issue #4748)

## Goal
Show an English sentence for each CRON expression on the recurring jobs page (tooltip) and a live preview in the inline editor.

## Steps
1. `describeCron` helper on `cronstrue` (5-field only, 24h time, time zone appended) with unit tests.
2. `RecurringJobRow`: dotted underline + tooltip; editor: live preview and invalid-input message.
3. `RecurringJobsPage` tests for tooltip, preview and invalid draft.

## Decisions
- Descriptions stay in English (Ondra, 2026-12-19); no cronstrue locales. Answered Thufir's language question on PR #4723.
- Only 5 fields are accepted, matching the backend NCrontab parser.
