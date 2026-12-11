# NpgsqlReportingDataReader coverage gaps (#4582)

**Goal:** Cover the two gaps that grooming found are still untested. The rest of the issue (57014 → timeout, missing schema → empty freshness, HasMore) already has tests in
`backend/test/Anela.Heblo.Tests/Features/Reporting/Integration/NpgsqlReportingDataReaderIntegrationTests.cs`.

**Decision (unattended run):** This change adds tests only and leaves `NpgsqlReportingDataReader` untouched. The tests pin down how the reader behaves today, including the cases where it silently rounds.

## Task 1: Non-57014 Postgres errors propagate unwrapped
- `QueryAsync` against a missing table → raw `PostgresException` `42P01`, not wrapped.
- `GetFreshnessAsync` with an unrecognised error (dropped column → `42703`) → propagates.

## Task 2: `ReadRow` column-type dispatch mismatches
- Integer over fractional numeric → rounds half-to-even (12.7→13, 12.5→12, 13.5→14).
- Integer over numeric > Int64 → `OverflowException`.
- Integer / Decimal over non-numeric text → `FormatException`.
- Date over text → `InvalidCastException`; Boolean over int4 → `InvalidCastException`.

**Check:** `dotnet build backend/test/Anela.Heblo.Tests` and `dotnet format`. Then
`dotnet test --filter "FullyQualifiedName~NpgsqlReportingDataReaderIntegrationTests"`, which needs Docker for the Testcontainers Postgres.
