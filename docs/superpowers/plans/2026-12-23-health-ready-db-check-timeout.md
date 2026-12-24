# /health/ready DB check: own timeout, one retry, no cancellation telemetry (#4717)

## Problem
`AddNpgSql` check on `/health/ready` ran with the probe's request token. Aborted probes cancelled the
in-flight Npgsql command (TaskCanceledException @ NpgsqlWriteBuffer.Flush, 110 of 118 exceptions in P7D).

## Change (health check path only)
- New `DatabaseHealthCheck` (`API/HealthChecks/Database`) replaces `AddNpgSql`; same name `database`, tags `db`, `postgresql`, failure status Unhealthy.
- Own 3 s `CancellationTokenSource`; the caller's token is not linked.
- Caller token already cancelled -> `Degraded` ("cancelled by the caller"), no query, no exception.
- Timeout / `NpgsqlException` -> one retry; still failing -> `Unhealthy`. Other exceptions -> `Unhealthy`, no retry.
- Consumers in repo: nightly E2E workflow curls `/health/ready` (HTTP code). The App Service health-check path is configured in Azure (not in repo; not verified here).
- Semantics for the readiness consumer are unchanged: a genuinely unreachable DB is still Unhealthy (HTTP 503); Degraded maps to HTTP 200 as for the existing schema checks.

## Tests
`DatabaseHealthCheckTests`: success, cancelled by caller (before / during query), DB timeout (+ recovery on retry), DB down, non-transient error.

## Out of scope
#4643 reload loop; Npgsql timeouts on user endpoints.
