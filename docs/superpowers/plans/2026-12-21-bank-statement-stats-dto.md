# Use DTO in GetBankStatementImportStatisticsResponse (#4420)

Goal: stop exposing the Domain type `DailyBankStatementStatistics` in the API response.

1. Add `DailyBankStatementStatisticsDto` (`Date`, `ImportCount`, `TotalItemCount`) in `Features/Analytics/Contracts`.
2. `GetBankStatementImportStatisticsResponse.Statistics` becomes `List<DailyBankStatementStatisticsDto>`.
3. `GetBankStatementImportStatisticsHandler` maps domain objects explicitly with `.Select(...)`.
4. Tests: add a mapping test to `GetBankStatementImportStatisticsHandlerTests`.
5. Frontend: the generated client type is renamed `DailyBankStatementStatistics` -> `DailyBankStatementStatisticsDto` (NSwag names the schema after the C# class); update the hook re-export and the chart component/test. JSON shape (property names, casing) is unchanged.

Validation: `dotnet build`, targeted `dotnet test`, `dotnet format`, `npm run build` + `npm run lint` (CI).
