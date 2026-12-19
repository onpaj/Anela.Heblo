# GoogleAdsErrorParser coverage gaps (#4519)

**Goal:** Cover the cases `GoogleAdsErrorParserTests` did not exercise. Grooming found that 3 tests already existed, so the 0% figure most likely came from a coverage run that left out the GoogleAds adapter test project.

**Decision (unattended run):** This is a tests-only change. The parser code stays as it is, and no process doc changes because no owned process code changed.

## Task 1: Add the missing cases to `backend/test/Anela.Heblo.Adapters.GoogleAds.Tests/Api/GoogleAdsErrorParserTests.cs`
- Precedence: a GoogleAdsFailure beats an ErrorInfo reason and the status. A reason beats the status. An empty `errors[]` falls through to the status.
- A failure with no message falls back to the envelope message. A malformed `errorCode` (missing, not an object, value not a string, empty) gives a null code.
- `requestId` is read from any detail entry.
- An envelope with no failure, reason or status (empty, missing or malformed `details`) gives a null code and keeps the message. A missing message becomes an empty string.
- JSON with no `error` object (array root, string `error`, no `error`, scalar root) falls back to the raw body. An empty body works.
- Truncation: more than 300 characters is cut to exactly 300, exactly 300 passes through, and JSON without an envelope is truncated too.

**Check:** `dotnet test backend/test/Anela.Heblo.Adapters.GoogleAds.Tests --filter "FullyQualifiedName~GoogleAdsErrorParserTests"` is green, and `dotnet format --verify-no-changes` is clean.
