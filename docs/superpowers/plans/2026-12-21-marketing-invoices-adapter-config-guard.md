# Config guard for MarketingInvoices adapter DI registration (#4468)

**Goal:** Meta/Google invoice adapters register `IMarketingTransactionSource` and `IRecurringJob` only when really configured.

1. Add `IsConfigured()` to `MetaAdsSettings` (AccountId + AccessToken) and `GoogleAdsSettings` (DeveloperToken + CustomerId), using `AdSettingsGuard` (ADR-008) so blanks and appsettings placeholders count as not configured.
2. In `AddMetaAdsAdapter` / `AddGoogleAdsAdapter`: bind settings, return early with a startup warning (`Console.Error`, same precedent as `AddGoogleAdsMarketingAds`; no logger exists at DI time) when not configured.
3. Verified consumers: `ImportMarketingInvoicesHandler` injects `IEnumerable<IMarketingTransactionSource>` (zero sources OK); `IAccountBudgetFetcher` / `MetaAdsTransactionSource` are only used inside the adapters.
4. Tests: `AdapterRegistrationGuardTests` (configured -> registered; blank/placeholder -> nothing).
5. Docs: remove the known quirk in `docs/processes/module-marketing-invoices.md`.
