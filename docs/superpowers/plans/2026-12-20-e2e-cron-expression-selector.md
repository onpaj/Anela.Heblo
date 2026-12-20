# Fix stale E2E test "should display cron expressions correctly" (#4751)

Goal: the test must assert only the cron expression, not the cell text (which also holds the sr-only description).

1. Add `data-testid="recurring-job-cron-expression"` to the `font-mono` span in `RecurringJobRow.tsx` (no visual change).
2. In `recurring-jobs-management.spec.ts` select `[data-testid="recurring-job-row"] [data-testid="recurring-job-cron-expression"]`; keep the cron regex and assertion unchanged.
3. Validate: `npm run build`, `npm run lint`; E2E core run on staging by IT-Tester.
