# Log context on ReportQueryTimeout (#4785)

Goal: make the slow reporting dataset identifiable from telemetry.

1. In `QueryReportDatasetHandler`, `catch (ReportQueryTimeoutException)`: log a Warning with structured properties `Dataset`, `StatementTimeoutSeconds`, `FilterFields` (column names only, never values), `Columns`.
2. Expose `NpgsqlReportingDataReader.DefaultStatementTimeout` as `internal` so the log reports the real limit (no behaviour change; reader logic untouched).
3. Test in `ReportingHandlersTests`: warning logged with dataset id, field names, no filter value; response still `ErrorCodes.ReportingQueryTimeout`.
