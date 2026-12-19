# CostOptimizedTelemetryProcessor test coverage (#4524)

**Goal:** Cover the filtering rules in `backend/src/Anela.Heblo.API/Infrastructure/Telemetry/CostOptimizedTelemetryProcessor.cs` with unit tests. Only tests are added; production code is unchanged.

**Approach:** A single xUnit class, `backend/test/Anela.Heblo.Tests/Infrastructure/Telemetry/CostOptimizedTelemetryProcessorTests.cs`, with a `Mock<ITelemetryProcessor>` as the next processor (same pattern as `LabelPollNotFoundTelemetryFilterTests`).

## Decisions

- **Environment variable isolation.** The trace rule reads the process-wide `ASPNETCORE_ENVIRONMENT`. The tests set it per case and put back the original value in `Dispose`. The class runs in its own collection with `DisableParallelization = true`, so no other test collection can see the changed value. I did not refactor the processor to inject the environment, because the issue only asks for tests.
- **Current behaviour is documented, not changed.** A failing `/api/health` request is dropped today, because the excluded-path rule runs before any success check. A test records this so that changing it later is a deliberate choice.

## Tasks

1. Request rules: health/monitoring prefixes (case-insensitive), static extensions, OPTIONS success vs. failure, fast success vs. fast failure, a path that contains "health" but doesn't start with it. Check: tests pass.
2. Dependency rules: a failed dependency is forwarded for every type/duration, the SQL 50 ms and HTTP 100 ms thresholds, other types are forwarded. Check: tests pass.
3. Trace rules: Production drops Verbose/Information and keeps Warning+. A missing variable counts as Production. Staging/Development forward everything. Check: tests pass.
4. Validation: `dotnet build`, `dotnet format --verify-no-changes`, filtered `dotnet test`.
