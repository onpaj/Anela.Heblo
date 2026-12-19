# Shoptet 429 throttling (#4545): review-fix plan

Follow-up to PR #4714 after Thufir's CHANGES_REQUESTED on `5f2f7979a`.

1. Merge `main` into the branch (no conflicts).
2. `int-guard-bypassable`: in `ShoptetRateLimitingTests`, set `RetryBaseDelaySeconds = 0` for the stock and
   product client options, so only the shared throttle can space the two attempts by more than 300 ms.
   Check: the theory still passes for all seven clients.
3. `docs/processes/job-double-shot-order-swap.md`: the order client retries 429 (up to 3 times, paced by the
   shared throttle); 5xx and timeouts are not retried.
4. PR description: correct file counts, document trade-offs (slower nightly run 02-03 UTC; stock throttle wait
   counts against the 8 s per-attempt timeout), and list the POST/PATCH-replay-after-429 safety as an assumption.
5. Answer Thufir on the PR, push, wait for re-review.
