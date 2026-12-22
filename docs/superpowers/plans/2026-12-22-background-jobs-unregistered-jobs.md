# BackgroundJobs: surface unregistered recurring jobs (#4794)

**Goal:** Make stored recurring-job rows without a registered `IRecurringJob` implementation visible as such, and refuse writes to them.

**Decisions** (spec gaps resolved from code):
- `IsRegistered` = job name present in the discovered-jobs lookup (`RecurringJobCategoryLookup.Build`), same source as `Category`.
- Update handlers get `IEnumerable<IRecurringJob>` injected; the guard sits after the not-found check and before any write. For cron, the existing cron-format validation still runs first.
- Frontend treats only `isRegistered === false` as unregistered, so a missing flag keeps the old behaviour.
- Generated client: only the `isRegistered` additions were applied; a local regeneration also dropped the Development-only `E2ETest` endpoints, which would be unrelated noise.
- Process docs `job-recurring-job-registration` and `module-background-jobs` updated.

## Tasks
1. Backend: `RecurringJobDto.IsRegistered`; set in list and single-job handlers. Tests per handler.
2. Backend: guards in `UpdateRecurringJobStatusHandler` / `UpdateRecurringJobCronHandler` returning `RecurringJobNotFound`, no write. Tests.
3. OpenAPI client: add `isRegistered`.
4. Frontend: separate bottom group "Neaktivní v tomto prostředí" (`groupJobsByCategory`), hint and disabled controls in `RecurringJobRow`. Page + grouping tests.
5. Docs and validation (build, format, lint, tests).
