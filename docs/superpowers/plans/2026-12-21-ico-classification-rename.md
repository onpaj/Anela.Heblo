# IcoClassificationRule / CompanyIco rename (#4419)

Pure rename, no behavior change.

1. `VatClassificationRule` -> `IcoClassificationRule` (class, file, DI registration, tests). `Identifier` stays `"ICO"` (persisted in rule rows).
2. `ReceivedInvoice.CompanyVat` / `ReceivedInvoiceDto.CompanyVat` -> `CompanyIco`; update `FlexiReceivedInvoiceMappingProfile`, fixtures and tests. `ReceivedInvoice` is not persisted by EF, so no migration. `SupplierVatId` is untouched (its XML doc reference is updated).
3. OpenAPI contract changes `companyVat` -> `companyIco`; the generated `api-client.ts` is updated accordingly (the frontend references it only there).
4. `docs/processes/feed-invoice-classification.md`: field name updated, obsolete known-issue bullet removed.
5. Validate: `dotnet build`, `dotnet format`, InvoiceClassification tests, `npm run build` + `npm run lint`.
