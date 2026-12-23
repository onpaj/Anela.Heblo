# Plaud CLI `[UNREACHABLE]` as upstream-unavailable (#4806)

Goal: treat CLI exit code 3 / `[UNREACHABLE]` output like an upstream 5xx so `PlaudPollingJob` logs a warning, counts it toward `UpstreamFailureAlertThreshold` and does not fail the Hangfire job.

1. `PlaudUpstreamUnavailableException.StatusCode` becomes `int?`; add a ctor without a status. Existing `(int, string)` ctor unchanged.
2. `PlaudCliClient`: add `IsUnreachable(stderr)`; in `RunCliCoreAsync`, throw `PlaudUpstreamUnavailableException(message)` for it (warning log). 5xx path and messages unchanged.
3. `PlaudPollingJob.HandleUpstreamFailure`: keep the HTTP-status warning; add a no-status warning variant.
4. Tests: shim-CLI test with the stderr from the issue (client); job test that consecutive unreachable runs reach the alert threshold.
