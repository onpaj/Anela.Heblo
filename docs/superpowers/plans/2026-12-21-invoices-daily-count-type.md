# Invoices-owned type for GetDailyCountsAsync (#4358)

Goal: remove the Domain.Features.Analytics dependency from `IIssuedInvoiceRepository` and `IssuedInvoiceRepository`. Follows the Bank precedent (`BankDailyCount` + `BankStatementStatisticsSourceAdapter`); the Analytics types stay the consumer-owned contract.

1. Add `InvoiceDailyCount` and `InvoiceCountDateType` in `Domain.Features.Invoices`.
2. Use them in `IIssuedInvoiceRepository.GetDailyCountsAsync` and `Persistence/Invoices/IssuedInvoiceRepository.cs`.
3. `InvoiceImportStatisticsSourceAdapter` maps `ImportDateType` -> `InvoiceCountDateType` and `InvoiceDailyCount` -> `DailyInvoiceCount`.
4. Update `IssuedInvoiceRepositoryTests` and `InvoiceImportStatisticsSourceAdapterTests`; behaviour unchanged.
5. Validate: `dotnet build`, `dotnet format`, Invoices/Analytics tests.
