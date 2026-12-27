---
process: calc-financial-overview
kind: calculation
module: financial-overview
summary: Monthly company income, expenses and stock value change (a P&L-style view) computed from the synced Flexi general ledger (completed months; current month live) and live stock-to-date warehouse values, with a year-over-year comparison, shown on Finanční přehled.
owns:
  - backend/src/Anela.Heblo.Application/Features/FinancialOverview/**
  - backend/src/Anela.Heblo.Domain/Features/FinancialOverview/**
  - backend/src/Anela.Heblo.Application/Features/Catalog/Infrastructure/FinancialOverviewStockValueAdapter.cs
  - backend/src/Anela.Heblo.API/Controllers/FinancialOverviewController.cs
  - backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerMonthlyTotalsReader.cs
  - backend/src/Anela.Heblo.Domain/Accounting/Ledger/ILedgerMonthlyTotalsReader.cs
verified_at: "bedfc9e90"
related: [calc-margins, sync-flexi-analytics]
---

# Financial overview (monthly income, expenses, stock change)

## Purpose
Answers "did the company make or lose money in a month, and how does this year compare to last
year?". For each calendar month it shows:

| Figure | Czech UI label | Meaning |
|---|---|---|
| Income | Příjmy | revenue booked on ledger class **6** (net of reversals) |
| Expenses | Náklady | costs booked on ledger class **5** (net of reversals) |
| Financial balance | Účetní bilance | Income − Expenses |
| Stock value change | Změna hodnoty skladu | value of stock at month end − value at month start, for the MATERIAL, POLOTOVARY and ZBOZI warehouses |
| Total balance | Celková bilance (vč. skladu) | Financial balance + stock value change |

It is a management view of the accounting, not the accountant's official P&L (see Known quirks).
Amounts are in CZK, excluding VAT (ledger amounts in local currency; VAT sits on balance-sheet
accounts, which are never read).

Consumers: page **Finanční přehled** (`/finance/overview`, menu Finance), in two view modes —
timeline (chart + cards + monthly table) and year-over-year comparison. API:
`GET /api/FinancialOverview` and `GET /api/FinancialOverview/comparison`, both gated by feature
`Finance_FinancialOverview` (role `finance.financial_overview.read`). No MCP tool exposes it.

## Trigger
No Hangfire job. Two paths:

1. **BackgroundRefresh cache warm-up** — task `IFinancialAnalysisService.RefreshFinancialDataAsync`
   (config `BackgroundRefresh:IFinancialAnalysisService:RefreshFinancialDataAsync`): hydration
   tier 3, `InitialDelay` 5 min, then every 4 h. It skips itself when the previous successful run
   was less than 10 minutes ago. Can be forced via `POST /api/backgroundrefresh/tasks/{taskId}/force-refresh`.
   Disabled in Conductor dev instances (`BackgroundServices:EnableHydration=false`).
2. **On request** (`GetFinancialOverviewHandler`, `GetFinancialComparisonHandler`) — reads the cache
   where it can, otherwise queries Flexi live (rules below).

## Data flow
Sources:
- **Synced ledger (completed months, #4768)** — `ILedgerMonthlyTotalsReader` (`LedgerMonthlyTotalsReader`) aggregates
  `flexi_raw.ledger_entry` (see `sync-flexi-analytics`) in SQL per entry date and cost centre: Σ amount where debit account
  starts `5`, credit `5`, debit `6`, credit `6`, plus a row count. Every **completed** month (before the current UTC month)
  is computed from it, in the overview request, the comparison and the cache warm-up, with **no FlexiBee call** while the month is trusted (fresh `OK`/`REPAIRED` reconciliation, see "Trusted month"); an untrusted month is read live.
  **Decision: completed months may lag FlexiBee by up to one night** (the sync runs 03:00 Europe/Prague; bookings made
  or changed after that appear the next night). It exists only when `AnalyticsDatabase:ConnectionString` is configured;
  otherwise every month is read live as before.
- **Ledger, live (FlexiBee REST, read-only)** — used for the **current / partial month** and as the **sync-gap
  fallback** (below). `ILedgerService.GetLedgerItems` (`LedgerService`, FlexiBee `ucetni-denik` query),
  called twice per period: once filtered on debit account prefixes `5`,`6` and once on credit
  account prefixes `5`,`6`. Each result is single-flighted and cached in `LedgerService` (6 h when the range ends before the current month, else 15 min; `FlexiLedger` config) under
  `ledger_{from}_{to}_{debit}_{credit}_{department}`.
- **Stock value** — `IStockValueService`, implemented by Catalog's
  `FinancialOverviewStockValueAdapter` → `IErpStockClient.StockToDateAsync` → FlexiBee
  `stav-skladu-k-datu` for warehouses **5 MATERIAL, 20 POLOTOVARY, 4 ZBOZI**. Not cached.

Cache warm-up (`RefreshFinancialDataAsync`):
1. Window = the last `MonthsToCache` **completed** months, ending on the last day of the previous
   month (UTC).
2. Income/expenses of the whole window are read **once**: one `ledger_entry` aggregation (`GetDailyTotalsAsync`, one
   reconciliation-check query and one watermark query for the whole range), live on a sync gap or for an untrusted
   month (see "Trusted month"; consecutive live months share one debit/credit query pair). Then, month by month, newest
   first, sequentially: the live stock change for that month. The analytics DB does not retry timeouts (below).
3. Writes `IMemoryCache` entries, 24 h expiry:
   `financial_monthly_data_{year}_{month}` (`MonthlyFinancialData`: income, expenses),
   `financial_stock_data_{year}_{month}` (`MonthlyStockChange`), and `financial_last_refresh`.

Overview request (`GET /api/FinancialOverview?months&includeStockData&excludedDepartments&includeCurrentMonth`):

| Request | Path |
|---|---|
| `excludedDepartments` non-empty | **Real-time**: completed months from the synced ledger (department filter applied to the cost-centre groups), current month (if requested), gap months and untrusted months (no fresh `OK`/`REPAIRED` reconciliation) live; stock change month by month live |
| `includeCurrentMonth=true`, no department filter | **Hybrid**: current month (1st → today) live + `months − 1` completed months from cache; full real-time if the cache is empty or the hybrid fails |
| neither | **Cached**: the last `months` completed months from cache; full real-time if no month is cached or reading fails |

Comparison request (`GET /api/FinancialOverview/comparison?years&includeStockData&excludedDepartments&includePartialMonth`):
1. `years` clamped to 2..3. **Cutoff date** = today (UTC) − `PartialMonthLagDays`; its year is the
   anchor year, its month the partial month, its day the cut day.
2. For each year (anchor, anchor−1, anchor−2), months 1..12; anchor-year months after the partial
   month are skipped; the partial month is skipped when `includePartialMonth=false`.
3. A full month without department filter is taken from the cache when present; otherwise it is computed
   from the synced ledger (live on a sync gap or for an untrusted month). The partial month is always computed live.
4. The partial month is cut at the same day in every year (`min(cutDay, daysInMonth)`), so
   e.g. 1.–27. September 2026 is compared with 1.–27. September 2025 and 2024. Its stock change is
   value(cut day) − value(1st).
5. Per year, YTD totals sum the months up to and including the partial month.

Nothing is persisted; a restart empties the cache and the next warm-up refills it.

## Logic & formulas
Per period, from the debit-filtered rows `D` and credit-filtered rows `C`:
```
Expenses = Σ D.amount where debit account starts with "5"  −  Σ C.amount where credit account starts with "5"
Income   = Σ C.amount where credit account starts with "6"  −  Σ D.amount where debit account starts with "6"
FinancialBalance = Income − Expenses
```
A row posted 5x→5x (reclassification) appears in both lists and nets to zero.

Stock value per warehouse and date = Σ (`Stock` × `Price`) over the stock-to-date rows, where
`Price` is FlexiBee's exact average warehouse price (`ExactAveragePrice` = tuz / stavMJ), not the
purchase price.
```
StockChange(month) = Σ_warehouse [ value(last day of month) − value(1st of month) ]
TotalBalance       = FinancialBalance + StockChange       (stock change 0 when unavailable)
```

**Department filter** (`excludedDepartments`, Flexi cost-centre codes, e.g. `BUVOL`): ledger rows
whose cost centre code is in the list are dropped (case-insensitive). Rows without a cost centre
are always kept. On the synced path this is done on the per-cost-centre SQL groups, which gives the same
numbers as the live path (covered by the reconciliation tests against a simulated ERP, and the SQL itself by a PostgreSQL integration test).

The stock change is never filtered by department.

**Sync gap fallback**: a completed month counts as synced only if `ledger_entry` has at least one row for it (any
account) **and** the ledger sync watermark (`flexi_raw.sync_state`, entity `ledger_entry`, the time up to which the last
run ingested changes) is at or after the start of the next month **and** the month is *trusted* (below). Otherwise
(history before `InitialBackfillFrom`, sync never succeeded, failed or cancelled run that left the watermark behind,
the night sync not yet run after month end, untrusted reconciliation) the month is read live from FlexiBee and one
warning per overview request (the comparison reads month by month, so it logs one warning per month read, each listing that month; the cache warm-up logs one warning for the whole window), `Synced ledger is missing, not fully synced or not reconciled for N completed month(s)
(YYYY-MM: reason; …)`, is logged. If reading `ledger_entry` throws, all completed months fall back to live with a warning whose reason is `synced ledger read timed out` (timeout: Polly per-attempt timeout, command timeout or SQLSTATE 57014) or `synced ledger read failed (<exception type>)`. The analytics DbContext does not retry timeouts (`DbResilienceOptions.RetryOnTimeout=false`; connection errors are still retried), so a stalled DB is hit once, not 4× at 10 s.

**Trusted month (#4771)**: the latest `flexi_raw.ledger_month_check` row of the month (written by the ledger
reconciliation, `sync-flexi-analytics`) must have status `OK` or `REPAIRED` and `checked_at` not older than
`FinancialAnalysisOptions:TrustedCheckMaxAgeDays` (default 8, so one missed weekly full pass is tolerated). A missing
row, `FAILED`, `FAILED_GUARD` or a stale check makes the month untrusted: it is read live (reason `no reconciliation
check`, `reconciliation FAILED`, `reconciliation stale (checked …)` in the warning). Trust is per month and independent
of the department filter; the zero-row and watermark rules still apply on top. If `ledger_month_check` cannot be read
(table missing, query error) a warning `Ledger month checks cannot be read` is logged and only the zero-row/watermark
rules apply (the #4768 behaviour); the page never fails because of it. With no check rows at all (reconcile never ran
in an environment) every completed month goes live: slow but correct.

**Summary** (timeline view): totals and plain arithmetic monthly averages of income, expenses,
balance, stock change and total balance over the returned months.

**Page defaults** (`FinancialOverview.tsx`): period "current year" = completed months of this
year (`months = current month index`, +1 when "include current month" is ticked); other periods
6, 13, 26 months or current + previous year. Stock data on, current month off, comparison 2
years. The **Buvol** cost centre is excluded by default once the department list loads
(`GET /api/Departments`, Flexi `stredisko`, cached 10 min). The comparison passes the page's
"include current month" toggle as `includePartialMonth`.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `FinancialAnalysisOptions:MonthsToCache` | 24 (class default); **30** in `appsettings.Production.json` | completed months the warm-up caches |
| `FinancialAnalysisOptions:TrustedCheckMaxAgeDays` | 8 | maximum age in days of an `OK`/`REPAIRED` month check before the month is read live |
| `FinancialAnalysisOptions:PartialMonthLagDays` | 5 | days subtracted from today to pick the comparison cutoff, absorbing late bookkeeping |
| `BackgroundRefresh:IFinancialAnalysisService:RefreshFinancialDataAsync:InitialDelay` | `00:05:00` | delay before the first warm-up during hydration |
| `…:RefreshInterval` | `04:00:00` | warm-up interval |
| `…:HydrationTier` | 3 | runs after tiers 1–2; above the production readiness tier (2), so a failure does not block start-up |
| `…:Enabled` | true | |

## Runtime facts
- **Attributing slow `ucetni-denik` calls (#4725).** `LedgerService` logs every live FlexiBee call as `FlexiLedger.QueryCompleted outcome=ok` or `FlexiLedger.QueryFailed outcome=timeout|error` with `from`, `to`, `spanDays`, `debit`, `credit`, `dept`, `rows` (success only) and `elapsedMs`. `debit=5,6` with a span of up to 30 months is the FinancialOverview real-time path; single-month 5,6 pairs are the warm-up or comparison; `debit=50`/`51,52` etc. are margin cost providers; no prefix with `rows` in the tens of thousands is a whole-period read. The background sync logs `FlexiLedger.SyncQueryCompleted mode=incremental|backfill` per page.
- **Ledger cache (#3858).** `LedgerService` single-flights concurrent identical `ucetni-denik` queries (one FlexiBee call per cache key, other callers await it; a caller abort does not cancel the shared call) and caches a result for `FlexiLedger:ClosedPeriodCacheMinutes` (default 360) when `dateTo` is before the first of the current local month, else `FlexiLedger:OpenPeriodCacheMinutes` (default 15). Failures are never cached. Each real call logs `FlexiLedger.QueryCompleted` with `spanDays`, `rows`, `elapsedMs`. `ucetni-denik/query` is the dominant p95 driver of the FlexiBee dependency (see `docs/integrations/flexi-api.md`, Known slow endpoints).
- The 08/2026 dip in Změna hodnoty skladu (−685k Kč, of which materials −652k) is stocktaking
  write-off **I-00075/2026** (3.8.2026, 193 label lines ETI*), booked in Flexi at 489,723 Kč
  MD 501001 / D 112001 — agent memory investigation — 2026-10-02.
- Flexi books stock continuously: receipts MD 112 / D 111, consumption and stocktake write-offs
  MD 501 / D 112 — agent memory investigation — 2026-10-02.

## Known quirks
- **The default page view never uses the cache**, but since #4768 it no longer queries the ledger in FlexiBee for
  completed months either: the Buvol exclusion forces the real-time path, which reads `ledger_entry`. Remaining
  live calls per load: the current month's ledger pair (when requested), any completed month that is untrusted (#4771: no fresh `OK`/`REPAIRED` reconciliation) and the stock-to-date calls (comparison:
  up to 3 years × 12 months × 6).
- **Staleness (#4768).** Completed months come from the nightly sync, so they can be up to one night behind
  FlexiBee. Rows deleted in Flexi are never removed from `ledger_entry` (the sync only upserts), so a deleted
  booking keeps counting until it is cleaned up in the table (follow-up filed). A month cut short by a
  watermark that is ahead of the data (rows not ingested although the watermark passed the month) is not detectable
  by the watermark alone, but since #4771 a month without a fresh `OK`/`REPAIRED` reconciliation is read live.
- **Reconcile stops, page slows down (#4771).** If the ledger reconcile job stops running, every completed month
  becomes untrusted after `TrustedCheckMaxAgeDays` and is read live from FlexiBee (slow, but correct). The warning
  above and the reconcile job status show it.
- **Class 5 is not all operating cost** (agent memory, 2026-09): the expense figure takes every
  `5…` account, so it includes group **58x** (změna stavu zásob vlastní činnosti / aktivace, a
  contra-cost, on 2020–2026 about −3.33 M Kč net) and **59x** (income tax, about +1.85 M Kč).
  Expenses therefore do not reconcile with the accountant's operating costs.
- **"Celková bilance" double-counts stock movement.** Flexi books stock continuously (see Runtime
  facts), so material consumption and stocktake write-offs are already in Náklady (501); adding the
  stock change counts them a second time (e.g. the August 2026 label write-off appears both as
  501 cost and as a materials drop). For own production the 58x activation likewise already
  mirrors the POLOTOVARY/ZBOZI movement. Not yet confirmed with the accountant (memory, 2026-10-02).
- The 2026-10-02 memory investigation describes the stock as valued at today's query-41
  `cenanakup`; the code on main has used the warehouse valuation (`ExactAveragePrice`) since #4295
  (2026-09-24), so that observation may predate the deploy or describe an older run.
- **A failed stock-to-date call reads as 0.** `GetWarehouseStockValueAsync` catches every
  exception and returns 0 for that warehouse/date, so a Flexi timeout shows as a swing of the whole
  warehouse value in one month — and the warm-up caches it for 24 h.
- **A failed month shows as zero.** The warm-up logs and skips a month whose stock query fails, and skips the whole refresh (no `financial_last_refresh`) when reading the income/expense totals fails;
  the cached path then returns income 0 / expenses 0 for it instead of falling back to live data
  (it only falls back when *no* month is cached).
- **Day-1 stock movements may be lost.** Month change = value(last day) − value(1st). If
  `stav-skladu-k-datu` returns the end-of-day state (not verifiable in the repo), movements booked
  on the 1st fall between two months and are counted in neither.
- **Month boundaries are UTC.** "Previous month", "today" and the comparison cutoff come from
  `DateTime.UtcNow`; for the first 1–2 h of a month (Prague time) the app still treats the
  previous month as current.
- **Dead config**: `FinancialAnalysisOptions:RefreshInterval` in `appsettings.Development.json` and
  `appsettings.Test.json` binds to nothing; the interval lives under `BackgroundRefresh`.
- The cache status check only looks at the last 24 months, regardless of `MonthsToCache`.
- Stock change ignores the department filter, so "Celková bilance" with Buvol excluded still
  contains any Buvol stock movement in those three warehouses.

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/FinancialOverview/Services/FinancialAnalysisService.cs` — every formula, cache key and path choice
- `backend/src/Anela.Heblo.Application/Features/FinancialOverview/FinancialOverviewModule.cs` — DI + BackgroundRefresh registration
- `backend/src/Anela.Heblo.Application/Features/FinancialOverview/FinancialAnalysisOptions.cs` — options
- `backend/src/Anela.Heblo.Application/Features/Catalog/Infrastructure/FinancialOverviewStockValueAdapter.cs` — stock value per warehouse/date
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Analytics/LedgerMonthlyTotalsReader.cs`, `backend/src/Anela.Heblo.Domain/Accounting/Ledger/ILedgerMonthlyTotalsReader.cs` — SQL aggregation of `flexi_raw.ledger_entry` for completed months
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Accounting/Ledger/LedgerService.cs` — ledger query + single-flight cache, 6 h closed / 15 min open (owned by `calc-margins`)
- `backend/src/Adapters/Anela.Heblo.Adapters.Flexi/Stock/FlexiStockClient.cs`, `FlexiStockMappingProfile.cs` — stock-to-date call and price mapping
- `backend/src/Anela.Heblo.API/Controllers/FinancialOverviewController.cs` — endpoints and defaults
- `frontend/src/components/pages/FinancialOverview.tsx` — page defaults (Buvol exclusion, period → months)
- `backend/test/Anela.Heblo.Tests/Application/FinancialOverview/` — service, handler and stock adapter tests
- `backend/test/Anela.Heblo.Adapters.Flexi.Tests/Analytics/FinancialOverviewLedgerEntryTests.cs` — service arithmetic, department exclusion, gap fallback and reconciliation trust (status, age limit, missing check table) for `ledger_entry` vs a simulated live ERP (in-memory provider)
- `backend/test/Anela.Heblo.Adapters.Flexi.Tests/Analytics/LedgerMonthlyTotalsReaderIntegrationTests.cs` — the SQL aggregation on a real PostgreSQL (Testcontainers)
