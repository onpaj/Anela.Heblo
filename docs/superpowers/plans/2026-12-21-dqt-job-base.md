# DqtJobBase: dedupe ExecuteAsync in the 5 DQT jobs (#4368)

Refactor only; behaviour unchanged.

1. Add abstract `DqtJobBase : IRecurringJob` owning `ExecuteAsync` (enabled check, target date from `TimeProvider`, start log, `DqtRun.Start` with `Scheduled` trigger, persist, runner call).
2. Concrete jobs keep their constructors/DI and `Metadata`; they override `TestType`, `GetTargetDate(today)` (Invoice and StockWriteBack: yesterday, others: today) and `RunAsync` (Invoice -> `IInvoiceDqtJobRunner`, others -> `IDriftDqtJobRunner`).
3. Add `DqtJobBaseTests` (disabled skip, date offsets, persisted Scheduled run, runner called); existing per-job tests stay unchanged.
