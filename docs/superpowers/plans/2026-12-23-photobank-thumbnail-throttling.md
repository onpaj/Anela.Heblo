# Photobank thumbnail throttling (#4814)

Goal: `PhotobankGraphService.GetThumbnailAsync` honours `Retry-After`, limits concurrency and retries Graph 429.

Decisions (recorded here, issue leaves them open):
- No Polly in the Microsoft365 adapter; a small explicit loop is used because the retry must release the concurrency permit while waiting and needs the raw header for logging.
- Limit: static `SemaphoreSlim`, 6 concurrent calls. Retries: 2 (3 attempts). Delay: `Retry-After` capped at 5 s, 1 s when absent.
- Parsing via `response.Headers.RetryAfter` (delta and date); date converted to a non-negative delta.
- Final fallback unchanged: `Throttled(retryAfter)` -> 503.

Steps (TDD):
1. Tests in `PhotobankGraphServiceThumbnailTests`: 429->200, date header, cap, absent header default, retry bound, raw header in log, concurrency across instances. Handler test for sub-second rounding.
2. Implement loop, gate, `ParseRetryAfter`; internal ctor with injectable delay for tests.
3. Update `docs/processes/module-photobank.md` Known quirks; run `python3 scripts/process-docs/check.py index`.
4. Validate: `dotnet build`, `dotnet format`, Photobank tests.
