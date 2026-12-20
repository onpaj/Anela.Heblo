---
process: job-double-shot-order-swap
kind: job
module: shoptet-orders
summary: Every 5 minutes (and, once its flag is on, before each picking-list print) replaces double-shot V variant lines in open Shoptet orders with their S mirror product set, so set components are deducted, picked and invoiced; orders an add-on parked in the hold status are released to Nová afterwards.
owns:
  - backend/src/Anela.Heblo.Application/Features/ShoptetOrders/DoubleShotSwap/**
  - backend/src/Anela.Heblo.Application/Features/ShoptetOrders/Infrastructure/Jobs/SwapDoubleShotOrdersJob.cs
  - backend/src/Anela.Heblo.Application/Features/ShoptetOrders/Infrastructure/ShoptetOrdersDoubleShotPickingPreparerAdapter.cs
  - backend/src/Anela.Heblo.Application/Features/ShoptetOrders/EshopOrderDetail.cs
  - backend/src/Anela.Heblo.Application/Features/ShoptetOrders/NewEshopOrderItem.cs
  - backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/Orders/ShoptetOrderClient.Items.cs
  - backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/Orders/Model/OrderItemModels.cs
  - backend/src/Anela.Heblo.Domain/Features/Catalog/DoubleShotCodeRule.cs
verified_at: "470c545cc"
related: [flow-picking-list, feed-issued-invoices]
---

# Double-shot V to S order swap

## Purpose
A double-shot product exists twice in Shoptet. The **V variant** (e.g. `SA015030V`) is a plain
product shown on the e-shop for customers to order. Its mirror **S product set** (`SA015030S`)
carries the composition (the set components). A V line deducts and picks nothing useful, so each
V line in an open order must be replaced by the S set: then Shoptet deducts the component stock,
the warehouse picking list shows the components, and Flexi invoices follow the item edits.
Nobody does this by hand; the visible result is in Shoptet (order items, an internal note) and in
the warehouse picking list.

A third-party Shoptet add-on parks every new order containing a V product in a **hold status**
(production: 88 "SadySwap") as its first rule, so the add-on's own payment/status automations leave it
alone. The sweep swaps those orders first and then moves them to Nová (-1), where the standard
flow continues.

The real side effect is switched **off by default**: until feature flag
`is-double-shot-order-swap-enabled` is on, the sweep only logs what it would do (dry run).

## Trigger
- Hangfire recurring job `swap-double-shot-orders`, cron `*/5 * * * *` (every 5 minutes,
  Europe/Prague), category Warehouse, `DefaultIsEnabled = true`. Can be disabled or triggered
  from the Recurring Jobs admin page (the job checks `IRecurringJobStatusChecker` first).
- Pre-step of every picking-list print: `ExpeditionListService` calls
  `IPickingListOrderPreparer` (adapter `ShoptetOrdersDoubleShotPickingPreparerAdapter`) before
  building the list. This covers all four entry points of `flow-picking-list`. A failure is
  logged as a warning and printing continues. The pre-step sweep is time-boxed to 60 s
  (`DefaultSweepTimeout`, including the wait for the sweep lock): past that it is cancelled,
  logged as a warning, and printing continues; an interrupted swap is healed by a later run. The pre-step runs only while the flag is on; with
  the flag off it returns at once and the recurring job alone produces the dry-run log.
- Flag `is-double-shot-order-swap-enabled` (default `false`): off = dry run, on = writes.

## Data flow
0. If `ShoptetOrders:DoubleShotSwapHoldStatusId` is set: `GET /api/orders?statusId={hold}`, all
   pages (code, status, creation time). These held orders are processed first, regardless of
   lookback. A failed listing is logged as an Error and counted as a failed listing.
1. Fetch stock supplies (`IEshopStockClient.ListAsync`) and keep distinct codes matching the V
   rule (`DoubleShotCodeRule`, `^SA\d+V$`; S code = same code with trailing `V` -> `S`).
2. For each V code: `GET /api/orders?productCode={V}&creationTimeFrom={now - lookback}`, all
   pages. Lookback = `ShoptetOrders:DoubleShotSwapLookbackDays` (14, clamped to at least 1).
   Union the orders (code + status id from the list response). A failed listing is logged as
   an Error and counted as a failed listing; orders behind it are missed this run.
3. Drop orders whose list status is not eligible, without a detail call and without a log line
   per order (only counted in the summary). For each remaining order: `GET /api/orders/{code}`
   (404 = skip) and plan the swap; the status re-read from the detail still decides.
4. Per V line, apply (flag on):
   - `POST /api/orders/{code}/item` - `itemType: product-set`, code = S, same amount, unit price
     with VAT, VAT rate and `priceRatio`, `remark` = tag `auto-swap {V} #{vItemId}`;
   - `DELETE /api/orders/{code}/item/{vItemId}`.
5. Held orders only (detail status = hold status): when the order holds no V line any more (all
   planned swaps succeeded, no line skipped), re-read the status (`GET /api/orders/{code}`) and,
   if it is still the hold status, `PATCH /api/orders/{code}/status?suppressEmailSending=true&suppressSmsSending=true`
   to `ShoptetOrders:DoubleShotSwapReleaseStatusId` (-1 Nová), so the customer gets no e-mail or
   SMS for the round trip (documents linked to the status are still generated). Otherwise the
   order stays held.
6. If at least one swap completed: `PATCH /api/orders/{code}/notes` appends to `eshopRemark`
   `Automaticky prohozeno: SA015030V → SA015030S (2 ks); ...` (Unicode arrow, as the code emits).
7. Log a summary: orders scanned, orders skipped as not eligible, lines swapped / healed /
   failed, failed orders, failed listings, orders released, orders still held, and a dry-run marker. The summary is a Warning when
   any listing failed, Information otherwise. A busy sweep logs a separate warning instead.

Target: Shoptet order items, `eshopRemark`, and the status of held orders only. No Heblo table is written.

## Logic & formulas
- Eligible order states: `ShoptetOrders:DoubleShotSwapEligibleStatusIds`; empty (the default)
  means -1 Nova, 3 Ceka se na platbu, 32 Zaplaceno, -2 Vyrizuje se, 35 Poznamka, 73 Oprava-robot,
  -3 Vyrizena. Never 26 (Bali se) or later carrier states: those are past picking. -3 is eligible
  because orders rung up directly in the physical shop are created straight in Vyrizena and never
  pass through the earlier states; such an order is swapped but its status is never changed (only
  held orders are ever moved).
  Caveat: -3 is also the state `CompleteDeliveredOrdersJob` moves delivered orders into, so a V order
  that was missed earlier and has since shipped and completed would also be rewritten after
  fulfilment. Shoptet's behaviour for item POST/DELETE on -3 orders is not yet documented in
  `docs/integrations/shoptet-api.md`; check the dry-run log for -3 candidates before enabling the flag.
- Only lines with `itemType == product` and a V code are swapped. Each V line is planned alone,
  so two V lines with the same code are swapped separately (the tag carries the V item id).
- Swap = two calls, POST S then DELETE V; Shoptet has no atomic swap. Order of calls matters:
  a crash between them leaves both lines, never neither.
- Self-healing: if a `product-set` line whose `remark` equals the tag already exists, the POST
  is skipped and only the V line is deleted.
- A V line with amount <= 0 or unit price with VAT <= 0 is not swapped (logged as Warning), so a
  paid V line is never replaced by a free S line. A heal still proceeds for such a line: its S
  line already exists.
- POST 422 on a line: logged as error, V stays, the sweep continues with the next line. POST 409
  or any other POST error: the rest of that order waits for the next sweep; other orders continue.
- DELETE failure of any kind (after a successful POST, or in a heal): the order now holds both
  the V and the S line. Logged as Error naming both codes; the rest of that order waits, no note
  is written for that line. The next run retries the delete (heal).
- One sweep at a time: static lock, waits max 2 minutes; a second caller logs a warning and
  returns an empty summary (counted as SkippedBusy).
- Dry run: all reads still happen, every planned action is logged, no write call is made. A held
  order logs "would release it to status -1" and stays held.
- Hold status: added to the eligible states automatically. A held order is released only when it
  is clean (every planned swap done, no zero amount/price V line left) **and** its status is still
  the hold status right before the release, so a status someone else set meanwhile is never
  overwritten. A held order with no V line at all is released too. A failed swap (e.g. 422, S set
  missing) keeps the order held: it never reaches picking with a V line.
- Stuck alert: a held order still held after the run, created more than 15 minutes ago
  (`HoldAlertAfter`; creation time stands in for "entered hold", as the add-on holds at creation),
  logs a Warning naming the order on every run.
- A failed release (status call error) is a Warning; the order is clean, so the next run only
  re-checks and releases it.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `FeatureManagement:is-double-shot-order-swap-enabled` | `false` | Off = dry run (log only) |
| `ShoptetOrders:DoubleShotSwapEligibleStatusIds` | `[]` = -1, 3, 32, -2, 35, 73, -3 | Order states in which lines may be rewritten |
| `ShoptetOrders:DoubleShotSwapLookbackDays` | `14` | How far back (creation time) orders are searched |
| `ShoptetOrders:DoubleShotSwapHoldStatusId` | unset; `88` in `appsettings.Production.json` | Status the add-on parks new V orders in; unset = no hold handling (the test store has no such status) |
| `ShoptetOrders:DoubleShotSwapReleaseStatusId` | `-1` | Status a clean held order is moved to |
| `Hangfire:SchedulerEnabled` | `false`; `true` in Production | Whether recurring jobs are scheduled at all |
| `ShoptetApi:BaseUrl`, `ShoptetApi:ApiToken` | secrets | Shoptet REST access |

The status list default is empty on purpose (the config binder merges arrays index-wise); the
service applies `.Distinct()` to a configured override. Feature flags can be overridden at
runtime in the admin UI (table `FeatureFlagOverrides`).

## Runtime facts
- Shoptet has no atomic swap. `PATCH /api/orders/{code}/item/{id}` changing `code`/`itemType`
  only relabels the line (no components, no stock movement) - never use it. - `docs/integrations/shoptet-api.md` 3.17 - 2026-10-12
- `POST .../item` with `product-set` expands components and deducts stock; `DELETE` returns the
  V line's stock. Works in states -1/-2 and after an invoice; invoices follow item edits. - `docs/integrations/shoptet-api.md` 3.17 - 2026-10-12
- Item edits are not written to order history, hence the `eshopRemark` note. - same - 2026-10-12
- `GET /api/orders?productCode=` matches a line code exactly. - `docs/integrations/shoptet-api.md` 3.8 - 2026-10-12
- Order codes of deleted orders are reused by Shoptet. - `docs/integrations/shoptet-api.md` 3.17 - 2026-10-12
- Production hold status is 88 "SadySwap"; status 23 does not exist in production. The add-on's hold rule was already live on 2026-10-13 (order 126021989 parked in 88 at creation). - `GET /api/orders/statuses` on prod - 2026-10-14
- Prod mirror sets are SA014-SA017 x 005/030/100, codes ending in S (e.g. `SA015030S` <-> `SA015030V`). Test store 780175 has no real V/S pair (its set `SA014030` has no suffix). - #4479 on the prod stock CSV, test probe - 2026-10-12

## Known quirks
- The order note can be lost permanently: if appending the note fails, or the sweep is cancelled
  after a successful swap but before the note, the order is swapped without a note. The next run
  finds no V line, so it never writes the note (logged as Warning).
- A failed DELETE after a successful POST leaves V and S both in the order (double charge and
  double stock) until a later run deletes V. The next run retries the delete; if the Error keeps
  repeating for the same order, remove the V line by hand in Shoptet.
- Race with a parallel print: `CreatePickingListAsync` runs outside the sweep lock, so a job
  sweep can edit an order that a parallel synchronous print has just printed with its V line.
- Releasing a held order is a read-then-PATCH with no conditional update in Shoptet: staff or the add-on can
  change the status in the few hundred milliseconds between the re-read and the PATCH, and the lock is per process.
- A held order whose only remaining V lines are deliberately skipped (zero amount or price) is never released
  and stays in hold; it only produces the 15-minute stuck-order Warning, so it needs a manual decision.
- One sweep at a time (static lock, 2-minute wait); a second caller logs a warning and skips.
  Hangfire runs a single worker, so the job and a scheduled print never overlap; contention is
  only possible with the synchronous "Spustit tisk oprav" / "Tisknout zakazku" endpoints.
- With the flag on, each picking-list print runs a sweep first (extra Shoptet calls: one stock-supplies
  download, one list call per V code, one detail call per eligible candidate order), capped at
  60 s. A print that hits the cap can still show V lines that the sweep did not reach.
- A listing call that still fails after the order client's retries (a 429 is retried up to the configured attempts, each attempt paced on the shared Shoptet throttle; 5xx is not retried) hides that V code's orders
  for the run; the summary's failed-listings count and Warning level surface it.
- A missing S set surfaces as a logged 422 and the V line stays; nothing is written for it.
- The suppress query parameters come from the Shoptet OpenAPI spec and were not exercised on a
  live store; the first real release should be checked for a missing customer e-mail/SMS.
- The hold step itself (add-on moving the order into 88) is the add-on's status change: its own
  e-mail/SMS settings decide whether the customer is notified there, not Heblo.
- Payment during hold (unverified): if a payment arrives while an order is held, it is unknown
  whether the add-on re-processes it after the release to Nová, or moves it out of hold early
  (then it is swapped by the plain sweep but not released). Check with a test order after rollout.
- The production hold status is 88 "SadySwap", read via `GET /api/orders/statuses` on 2026-10-14.
  Status 23, announced first, does not exist in production: with 23 configured, held orders were
  dropped as not eligible and would have stayed parked forever.
- The note append is read-modify-write without concurrency control (see `module-shoptet-orders`).

## Rollout
Actual state (as validated in ANE-304):
- The add-on's hold rule has been parking V orders in status 88 since 2026-10-13.
- The sweep has been running in production since 2026-10-21, not as a dry run. Production works
  only because the App Service setting `ShoptetOrders__DoubleShotSwapHoldStatusId=88` overrides
  the config value; before this change `appsettings.Production.json` still held 23.
- The state of the `is-double-shot-order-swap-enabled` flag is to be verified (not checked from
  this repo).

Order that must hold in general: a hold rule switched on while Heblo is in dry run parks orders
forever, so Heblo must be live before the add-on's rule is on.

After deploying this change (manual step): delete the App Service setting
`ShoptetOrders__DoubleShotSwapHoldStatusId`, then check the logs that the sweep still reads
hold status 88.

Before enabling the flag, check on the test store that the S line remark
(`auto-swap SA015030V #123`) is not printed on the invoice PDF / order e-mail (unverified).

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/ShoptetOrders/DoubleShotSwap/DoubleShotOrderSwapService.cs` - sweep, lock, list-status pre-filter, POST/DELETE failure handling, note
- `backend/src/Anela.Heblo.Application/Features/ShoptetOrders/DoubleShotSwap/DoubleShotSwapPlanner.cs` - pure planning, tag and heal rule, zero amount/price guard
- `backend/src/Anela.Heblo.Application/Features/ShoptetOrders/Infrastructure/Jobs/SwapDoubleShotOrdersJob.cs` - recurring job and flag, `[AutomaticRetry(Attempts = 0)]`
- `backend/src/Anela.Heblo.Application/Features/ShoptetOrders/Infrastructure/ShoptetOrdersDoubleShotPickingPreparerAdapter.cs` - picking-list pre-step
- `backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/Orders/ShoptetOrderClient.Items.cs` - item add/delete/read, list by product code
- `backend/src/Anela.Heblo.Domain/Features/Catalog/DoubleShotCodeRule.cs` - V/S naming rule
