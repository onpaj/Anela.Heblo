# Shoptet API — Integration Findings

> **Living document.** Every new finding about the Shoptet API MUST be added here before it is used elsewhere.
> API reference: https://api.docs.shoptet.com/shoptet-api/openapi
> OpenAPI spec: https://api.docs.shoptet.com/_bundle/Shoptet%20API/openapi.json

---

## 1. Overview

Shoptet is an e-commerce platform that exposes a REST API at `https://api.myshoptet.com`. The project uses the REST adapter `Anela.Heblo.Adapters.ShoptetApi` for all Shoptet operations (invoices, stock, expedition, orders, ShoptetPay payouts).

---

## 2. Authentication

- **Add-on (OAuth2):** For apps published in the Shoptet app store.
- **Premium private access:** Direct API token in `Authorization: Bearer {token}` header.
- The project uses **premium private access** via `ShoptetPaySettings.ApiToken`.
- No sandbox/test environment is documented. All API calls hit the live store configured by the token.
- **Header name:** `Shoptet-Private-API-Token: <token>` — NOT `Authorization: Bearer`. Using Bearer returns 401.

---

## 3. Orders API

### 3.1 Endpoints

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/orders` | Create an order |
| `GET` | `/api/orders` | List orders (paginated, default 50, max 100) |
| `GET` | `/api/orders/{code}` | Get single order (optional `include` sections) |
| `GET` | `/api/orders/snapshot` | Async full export (jsonlines) — **403 without a registered `job:finished` webhook, see §3.11** |
| `PATCH` | `/api/orders/{code}/head` | Update basic info (email, addresses) |
| `PATCH` | `/api/orders/{code}/status` | Change status / mark paid / update payment method |
| `PATCH` | `/api/orders/{code}/notes` | Update remarks and 6 custom fields |
| `GET` | `/api/orders/{code}/history` | List history entries for an order |
| `POST` | `/api/orders/{code}/history` | Add a remark to order history (type: `comment` or `system`) |
| `DELETE` | `/api/orders/{code}/history/{id}` | Delete a specific history entry |
| `GET` | `/api/orders/history/snapshot` | Bulk async history export for up to 50 orders (gzip jsonlines, HTTP 202 + jobId) |
| `PATCH` | `/api/orders/status-change` | Bulk status update for multiple orders |
| `DELETE` | `/api/orders/{code}` | Delete order |
| `POST` | `/api/orders/{code}/item` | Add an order item — **verified, see §3.17** |
| `PATCH` | `/api/orders/{code}/item/{id}` | Change an order item — **do not use to change `code`/`itemType`, see §3.17** |
| `DELETE` | `/api/orders/{code}/item/{id}` | Delete an order item — **verified, see §3.17** |
| `POST` | `/api/orders/{code}/copy` | Duplicate order |
| `GET` | `/api/orders/{code}/pdf` | Download order as PDF |

### 3.2 Order Statuses

Statuses are store-specific (configured in Shoptet admin). Retrievable via `GET /api/eshop?include=orderStatuses`.

- **System statuses:** Negative integers (e.g. `-4` = Cancelled)
- **Custom statuses:** Positive integers
- Each status has: `id` (int), `order` (sequence), `name` (string), `markAsPaid` (bool)

### 3.3 POST /api/orders — Request Body

**Required fields:**
```json
{
  "email": "string (max 100)",
  "paymentMethodGuid": "string",
  "shippingGuid": "string",
  "currency": { "code": "CZK" },
  "billingAddress": {
    "fullName": "string",
    "street": "string",
    "city": "string",
    "zip": "string"
  },
  "items": [ ... ]
}
```

**Additional required fields (discovered via integration testing):**

- `phone` — required, must be in international format (e.g. `+420725191660`). Omitting it returns 422.
- When `paymentMethodGuid` is provided, `items` MUST include at least one item with `"itemType": "billing"`.
- When `shippingGuid` is provided, `items` MUST include at least one item with `"itemType": "shipping"`.
- Product items (`"itemType": "product"`) require a real, existing variant-level `code` in the store catalog. The API validates the code against the catalog — there is no suppress flag to bypass this via REST. Use a known real variant code (e.g. `OCH001030` — "Ochráním zadečky, 30ml" in the Anela test store).

**Back-dated mock orders (spec only, not yet verified live; issue #4740).** The OpenAPI body of `POST /api/orders` also has `creationTime` (ISO 8601 with basic offset, `2018-01-21T14:15:47+0100`; optional, default now), `statusId`, `externalCode` (**required**), `notes.eshopRemark` and `code`. `scripts/staging-refresh/shoptet_orders.py` uses them on the test store 780175 only; the first approved run must confirm that `creationTime` is honoured and that billing/shipping lines without `code` and with price `0.00` are accepted. Update this section with the result. `GET /api/orders` (list) returns `email` and `remark` but not `externalCode`, so the batch is found by e-mail in the list and confirmed by the marker in `notes.eshopRemark` from `GET /api/orders/{code}?include=notes`.

**suppress* flags do NOT work via REST.** Do not include `suppressProductChecking`, `suppressEmailSending`, `suppressStockMovements`, or `suppressDocumentGeneration` — the API returns 422 for unknown fields. (This is about the `POST /api/orders` **body**. `POST /api/orders/{code}/item` takes `suppressProductChecking` / `suppressStockMovements` as **query parameters** per the OpenAPI spec — not exercised yet, see §3.17.)

**Address fields** (both `billingAddress` and `deliveryAddress`):
`company`, `fullName`, `street`, `houseNumber`, `city`, `district`, `additional`, `zip`, `regionName`, `regionShortcut`, `companyId`, `vatId`, `taxId` — all max 255 chars.

**Item fields:**
```json
{
  "itemType": "product | billing | shipping | discount-coupon | volume-discount | gift | gift-certificate | generic-item | product-set | product-set-item | deposit",
  "code": "string (max 64)",
  "name": "string (max 250)",
  "variantName": "string (max 128)",
  "vatRate": "21",
  "itemPriceWithVat": "100.00",
  "amount": "1"
}
```

**IMPORTANT — numeric fields must be JSON strings.** `vatRate`, `itemPriceWithVat`, and `amount` must be sent as strings (e.g. `"21"`, `"1.00"`, `"1"`), not JSON numbers. Sending them as numbers returns 422. The correct field name for quantity is `amount` (not `quantity`).

**`product-set` in GET order response:** When an order contains a set product, Shoptet returns the set header as a `product-set` item in `items[]` (with its own SKU, e.g. `SA009`). The individual components are **not** in `items[]` — they are in the separate `completion[]` array as `product-set-item` entries, linked to the parent via `parentProductSetItemId` matching the parent's `itemId`. To build an expedition/picking list for sets, ignore `product-set` in `items[]` and instead expand it using the `product-set-item` entries from `completion[]`. Each `product-set-item` `amount` is **already the order total** for that component (component-per-set × set count) — use it **as-is**, do **not** multiply by the set quantity. (Corrected after order `126014786` printed doubled set-component quantities: 2× set `SA010` showed 4 of each component instead of 2.)


### 3.4 Shipping Methods

- Identified by `shippingGuid` (store-specific GUID, not portable between stores).
- Retrieve available methods: `GET /api/eshop?include=shippingMethods`
- Order response includes `shippingDetails` section (via `?include=shippingDetails`):
  - `branchId` — carrier branch identifier
  - `carrierId` — numerical carrier ID (primarily for Zásilkovna)

#### Known Shipping IDs (production store)

These are the numeric `shippingId` values used by `ShoptetApiExpeditionListSource` for the picking list scenario. The same IDs must be used when seeding test orders so the picking list can find them via `?f[shippingId]={id}`.

Source of truth: `backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/ShoptetApiExpeditionListSource.cs`

| ID | Constant Name | Carrier | PageSize |
|---|---|---|---|
| 21 | `ZASILKOVNA_DO_RUKY` | Zásilkovna | 8 |
| 15 | `ZASILKOVNA_ZPOINT` | Zásilkovna | 8 |
| 385 | `ZASILKOVNA_DO_RUKY_SK` | Zásilkovna | 8 |
| 370 | `ZASILKOVNA_DO_RUKY_CHLAZENY` | Zásilkovna | 8 |
| 373 | `ZASILKOVNA_ZPOINT_CHLAZENY` | Zásilkovna | 8 |
| 388 | `ZASILKOVNA_DO_RUKY_SK_CHLAZENY` | Zásilkovna | 8 |
| 487 | `ZASILKOVNA_ZPOINT_ZDARMA` | Zásilkovna | 8 |
| 481 | `ZASILKOVNA_ZPOINT_CHLAZENY_ZDARMA` | Zásilkovna | 8 |
| 6 | `PPL_DO_RUKY` | PPL | 8 |
| 80 | `PPL_PARCELSHOP` | PPL | 8 |
| 86 | `PPL_EXPORT` | PPL | 8 |
| 358 | `PPL_DO_RUKY_CHLAZENY` | PPL | 8 |
| 361 | `PPL_PARCELSHOP_CHLAZENY` | PPL | 8 |
| 379 | `PPL_EXPORT_CHLAZENY` | PPL | 8 |
| 97 | `GLS_DO_RUKY` | GLS | 8 |
| 109 | `GLS_EXPORT` | GLS | 8 |
| 489 | `GLS_PARCELSHOP` | GLS | 8 |
| 4 | `OSOBAK` | Osobak | 1 |

**2025+ carrier scheme** (added when PPL/Zásilkovna/GLS introduced new "box & výdejní místa / do ruky" methods on anela.cz; GUIDs `*-11f1-9239-bc241122355e`). These coexist with the legacy methods above — both still receive orders during the transition. GUIDs discovered via `GET /api/eshop?include=shippingMethods` (production anela.cz, `retail` group); numeric IDs supplied from Shoptet admin (not returned by the REST API).

| ID | Constant Name | Carrier | DisplayName | GUID |
|---|---|---|---|---|
| 490 | `PPL_BOX` | PPL | PPL přímo do PPL boxu | `6fc70492-6341-11f1-9239-bc241122355e` |
| 496 | `PPL_VYDEJNI_MISTA` | PPL | PPL výdejní místa a Alzaboxy | `8e6313c7-6342-11f1-9239-bc241122355e` |
| 493 | `PPL_DO_RUKY_NEW` | PPL | PPL do ruky | `53f8a8a5-6342-11f1-9239-bc241122355e` |
| 502 | `ZASILKOVNA_BOXY_VYDEJNI` | Zásilkovna | Zásilkovna boxy a výdejní místa | `68201aa2-6343-11f1-9239-bc241122355e` |
| 505 | `ZASILKOVNA_DO_RUKY_NEW` | Zásilkovna | Zásilkovna do ruky | `b1915a68-6343-11f1-9239-bc241122355e` |
| 511 | `GLS_BOXY_VYDEJNI` | GLS | GLS boxy a výdejní místa | `8448f4b6-6344-11f1-9239-bc241122355e` |
| 508 | `GLS_DO_RUKY_NEW` | GLS | GLS do ruky | `53db451b-6344-11f1-9239-bc241122355e` |

> `ResolveDeliveryHandling` classifies these by `Name`: `*_DO_RUKY*` → `NaRuky`; names containing `BOX` or `VYDEJNI` → `Box`. The legacy `7878c138-…` method (`ZASILKOVNA_ZPOINT`, id 15) was renamed in Shoptet to "Zásilkovna – Výdejní místa a Z-boxy" — `DisplayName` updated to match.
> ⚠️ The ID↔method pairing within each carrier was assigned from the order the methods appear in the `retail` response; confirm against Shoptet admin before relying on the picking-list filter.

**Important:** These are Shoptet admin-internal numeric IDs used in URL filter params (`?f[shippingId]=21`), not the `shippingGuid` used in the REST API order creation body. When seeding test orders via `POST /api/orders`, use the corresponding `shippingGuid` from `GET /api/eshop?include=shippingMethods` that maps to the desired shipping ID.

#### Order Statuses (known values from code)

Defined in `PrintPickingListOptions` and `ShoptetApiExpeditionListSource`:

| ID | Name |
|---|---|
| -2 | Vyřizuje se (Processing) — source state for picking list |
| 26 | Balí se (Packing) — PACK seed state; `PrintPickingListOptions.DesiredStateId`. **Only orders in this state are eligible for packing** (`ScanPackingOrder` returns `isEligible: false` otherwise). |
| 52 | Zabaleno (Packed) — order moves here after `MarkAsPacked` (single-package scan or `CompletePacking`). Confirmed live 2026-06-09. |
| 70 | Předáno přepravci (Handed to carrier) — EXP seed state |
| 73 | Oprava-robot — Fix source state (`FixSourceStateId`) |
| 88 | "SadySwap": double-shot hold (production only; the test store 780175 has no such status). A third-party add-on parks new orders with a V product here; `DoubleShotOrderSwapService` swaps them and releases them to -1. Read from prod via `GET /api/orders/statuses` on 2026-10-14. Status 23, the id announced first, does not exist in production. |

> **Reset a test order to packable:** `PATCH /api/orders/{code}/status` with `{"data":{"statusId":26}}` puts it back into "Balí se" so the packing flow can be re-run. Confirmed live 2026-06-09 on order 126000035.

> **Note:** Status 55 ("K Expedici") referenced in `ShoptetApiExpeditionListSource.DesiredStateId` does **not exist** in the store (confirmed via `GET /api/eshop?include=orderStatuses`). Seeding EXP-category orders uses status 70 instead.
> Custom status IDs for the hydration test are configurable: `Shoptet:StatusId:EXP` and `Shoptet:StatusId:PACK` in user secrets.

### 3.5 GET /api/orders — Filtering Parameters

> **Superseded by §3.8**, which lists the parameters actually accepted by the API, each verified
> against the live store. Two entries that used to be here are wrong: there is no `transport`
> filter (it is `shippingGuid`) and no `payment` filter (it is `paymentMethodGuid`); both return
> 400 `Unsupported query parameters found`.

- `statusId` — filter by status id; **use `statusId=` (not `status=`)** — the correct parameter name supports both positive custom IDs and negative system IDs (e.g. `?statusId=-2` for "Vyřizuje se" works correctly; `?status=-2` returns 400)
- `shippingGuid` — filter by shipping method GUID
- `paymentMethodGuid` — filter by payment method GUID
- `creationTimeFrom` / `creationTimeTo`, `changeTimeFrom` / `changeTimeTo` — ISO 8601 **with an explicit offset** (see §3.8)
- `code` — order code
- `page`, `itemsPerPage` — pagination; **max `itemsPerPage` is 50** (not 100; passing 100 is rejected)

Optional `include` sections: `notes`, `images`, `shippingDetails`, `stockLocation`, `surchargeParameters`, `productFlags`

**`?include=stockLocation`** — required to get the warehouse position on order items. The field is named `stockLocation` (a nullable string, e.g. `"H6/M11/R13"`) — there is no `warehousePosition` field. Without this include, `stockLocation` is absent from all items.

**`amount` field in GET response** — returned as a JSON decimal number (e.g. `1.000`), NOT a string and NOT an integer. Map to `decimal?` with `[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]`, then cast to `int` when needed.

**Fields in list response:** `code`, `guid`, `creationTime`, `changeTime`, `company`, `fullName`, `email`, `phone`, `remark`, `cashDeskOrder`, `customerGuid`, `paid`, `status`, `source`, `price`, `paymentMethod`, `shipping`, `adminUrl`, `salesChannelGuid`. **`externalCode` is NOT included.** Use `GET /api/orders/{code}` (single detail) to get `externalCode`.

**`shipping` object on `GET /api/orders/{code}`** — the single-order detail base response (no `include` needed) returns a `shipping` object with the same shape as the list endpoint, exposing `shipping.guid` and `shipping.name`. The Balení packing flow (`GET /api/orders/{code}?include=stockLocation,notes`) relies on these two fields to resolve the order's shipping method and derive carrier cooling.

**`status` object on `GET /api/orders/{code}`** — `status` (`{ "id": int, "name": string }`) is a **base field**, not an `include` section (there is no `status` include — see the include list above). It is present on every order response, including the `?include=stockLocation,notes` expedition/packing response. Confirmed live 2026-06-25 on order `126000040` (returned `status.id`). The Balení packing flow reads the order status from this single response — it does **not** need a second `GET /api/orders/{code}` round-trip.

### 3.6 PATCH /api/orders/{code}/notes — Update Remarks (operationId: updateRemarksForOrder)

Updates the order's remark/note slots. Any property omitted from the body is left unchanged on the server — the endpoint is a partial update.

**Request body:**
```json
{
  "data": {
    "customerRemark": "string or null",
    "eshopRemark":    "string or null",
    "trackingNumber": "string or null",
    "additionalFields": [
      { "index": 1, "text": "..." }
    ]
  }
}
```

- `customerRemark` — customer-facing note (what customer typed at checkout).
- `eshopRemark` — internal staff-facing note.
- `trackingNumber` — max 32 chars.
- `additionalFields` — optional, each `{ index: 1..6, text: string|null }`. Fields 1–3 max 255 chars.

**Success response (200):** `{"data":null,"errors":null}` — no meaningful body content.

**Field-to-GET-response mapping (names differ):**
- `customerRemark` (PATCH) ↔ `remark` (GET /api/orders list, GET /api/orders/{code}).
- `eshopRemark` (PATCH) ↔ `notes.eshopRemark` (GET /api/orders/{code}?include=notes only; NOT in GET /api/orders list response).

**NOT a history endpoint.** `PATCH /notes` overwrites `eshopRemark`. It does NOT create a history entry. To append rather than replace, the caller must first `GET /api/orders/{code}?include=notes`, read `data.order.notes.eshopRemark`, concatenate, then PATCH the combined value.

**Used by:** `BlockOrderProcessingHandler` — reads current `eshopRemark` via `GetEshopRemarkAsync`, appends the block reason on a new line, writes back via `UpdateEshopRemarkAsync`. Both methods are on `ShoptetOrderClient`.

**✅ Verified 2026-05-25 against test store (Shoptet token prefix 780175):**
- PATCH `additionalFields: [{ "index": 1, "text": "CHLAZENE-TEST" }]` → 200 `{"data":null,"errors":null}` _(verified with index 1; index 6 uses the same API path — round-trip confirmed)_
- GET `/api/orders/{code}?include=notes` → field round-trips correctly
- Production uses **index 6** (index 1 is reserved by an external system):
  ```json
  {
    "data": {
      "additionalFields": [{ "index": 6, "text": "CHLAZENE" }]
    }
  }
  ```

### 3.7 Heblo reservations for the 6 per-order additional fields

| Index | Reserved by | Value contract | Written when | Cleared when | Reader(s) | Limits |
|---|---|---|---|---|---|---|
| 1 | **RESERVED — external system** | Do not use; already claimed by a system outside Heblo | — | — | External system (unknown) | ≤ 255 chars |
| 2 | — unassigned — | | | | | ≤ 255 chars |
| 3 | — unassigned — | | | | | ≤ 255 chars |
| 4 | — unassigned — | | | | | length undocumented |
| 5 | — unassigned — | | | | | length undocumented |
| 6 | Expedition cooling marker | Literal string `"CHLAZENE"` for cooled orders; no other value ever written | Original expedition list print, if `ExpeditionOrder.IsCooled == true` | Never (write-only) | External / Shoptet operators (informational; nothing in Heblo reads it back) | length undocumented (we use 8 chars) |

**Before using an additional field in a new feature, claim it by updating this table in the same PR.** The fields are a finite shared resource (6 total) and the Shoptet API gives no per-field semantic protection — two callers writing to the same index will silently overwrite each other. The Heblo expectation is: one logical owner per index, documented here.

The Heblo client (`ShoptetOrderClient.SetAdditionalFieldAsync`) accepts any 1..6 index; there is no runtime guard tying an index to a feature. The guard is this table and code review.

Length limits: indices 1–3 are capped at 255 chars by the Shoptet API. Indices 4–6 are believed to support longer text but the exact cap has not been verified — measure before assuming.

### 3.8 GET /api/orders — verified query parameters (2026-09-22, production anela.cz)

Taken from the published OpenAPI spec and each one exercised against the live store. This
supersedes the earlier list in §3.5, which named parameters the API does not have.

| Parameter | Notes |
|---|---|
| `statusId` | Positive and negative ids both work. |
| `shippingGuid` | **This is the shipping filter — `transport` does NOT exist** and returns 400 `Unsupported query parameters found: transport`. |
| `shippingCompanyCode` | Carrier company code. |
| `paymentMethodGuid` | **`payment` does not exist.** |
| `creationTimeFrom` / `creationTimeTo` | Full ISO 8601 **with an explicit offset**. `2026-09-21` and `2026-09-21T00:00:00` both return 400. `+0200`, `+02:00` and `Z` are all accepted; URL-encode the `+` as `%2B`. Both bounds appear to be inclusive. |
| `changeTimeFrom` / `changeTimeTo` | Same format rules. |
| `codeFrom` / `codeTo` | Order-code range. |
| `customerGuid`, `email`, `phone` | `email` matches exactly, case-insensitively; `phone` international format only. |
| `productCode` | Orders containing a given product code. **Exact match on an `items[]` line code** (variant-level code, or the code of a `product-set` line); does not match set components in `completion[]` and is not a prefix match (`OCH001` finds nothing, `OCH001030` does). Verified on test store 2026-10-12. |
| `sourceId` | See `GET /api/orders/sources`. |
| `orderCodes` | Up to 50 comma-separated codes. **No other filter takes effect alongside it.** |
| `page`, `itemsPerPage` | `itemsPerPage` max 50; asking for 100 silently returns 50. |

**There is no `sort` parameter** (400) and **no `include` parameter on the list endpoint** (400) —
`include` exists only on `GET /api/orders/{code}`.

**The unfiltered list is not ordered by creation time.** Page 1932 of 1932 (the last page of the
full history) returned orders created 2026-06-20, not the oldest ones. Anything that needs to walk
the history deterministically must filter by `creationTimeFrom`/`creationTimeTo`, which is stable
because an order's creation time never changes.

**`orderCodes` does not return line items.** The response has exactly the list-endpoint shape —
`items[]` and `completion[]` are absent — so it cannot be used to batch-fetch order detail. Line
items require one `GET /api/orders/{code}` per order.

### 3.9 GET /api/orders/{code} — full response shape (verified 2026-09-22)

Top-level fields, no `include` needed:

```
code, guid, externalCode, customerGuid, birthDate, email, phone, addressesEqual,
creationTime, changeTime, cashDeskOrder, stockId, vatPayer, paid, language, referer,
clientIPAddress, adminUrl, billingAddress, deliveryAddress, price, source, status,
vatMode, billingMethod, paymentMethod, onlinePaymentLink, shipping, paymentMethods,
shippings, items, completion, salesChannelGuid
```

`items[]` entry fields:

```
productGuid, itemType, productType, name, variantName, ean, brand, remark, weight,
additionalField, amount, amountUnit, priceRatio, code, supplierName, warrantyDescription,
amountCompleted, itemId, itemPrice, unitPrice, displayPrices, recyclingFee, nonReturnable,
itemPriceVatBreakdown, purchasePrice, status, consumptionTax, stockLocation
```

Things that are easy to get wrong:

- **`itemPrice` is the LINE TOTAL, `unitPrice` is per unit.** Verified on a wholesale order:
  `amount` 5, `unitPrice.withVat` 357.50, `itemPrice.withVat` 1787.50.
- **Monetary values are JSON strings** (`"350.00"`), **quantities are JSON numbers** (`1.000`).
  Deserialise decimals with `JsonNumberHandling.AllowReadingFromString` to cover both.
- **`creationTime` / `changeTime` use the basic-format offset `+0200`, not `+02:00`.**
  `System.Text.Json` rejects that; `Anela.Heblo.Adapters.ShoptetApi.Analytics.Model.ShoptetDateTimeOffsetConverter`
  parses it. Npgsql then refuses to write a non-zero offset to a `timestamp with time zone`
  column, so normalise with `.ToUniversalTime()` before persisting.
- **`paid`, `vatPayer` and `cashDeskOrder` can be `null`**, not just true/false. Observed on
  September 2026 cash-desk orders. Model them as `bool?`.
- **A cancelled order (status `-4`, "Stornována") has `price.withVat` = `0.00` while its
  `items[].itemPrice` values stay intact.** Header-level revenue is therefore already
  storno-safe; anything summing item lines must exclude cancelled orders explicitly.
- **`purchasePrice`** is present on product lines — Shoptet's own cost of goods for that item.
- **The order header total equals** products + `shipping` + `billing` + discount lines
  (discounts are negative). Confirmed on orders with a coupon.
- **`exchangeRate` is quoted as order-currency-per-CZK.** A EUR order carries `0.03984064`, so
  the CZK amount is `price / exchangeRate`. CZK orders carry `1.00000000`.
- **`itemType` values seen in production** across the full 2018-2026 history (96,615 orders,
  529,740 lines): `product` (299,193), `shipping` (91,822), `billing` (90,850), `gift` (9,185),
  `product-set` (8,119), `discount-coupon` (1,917), `volume-discount` (1,227) and `service` (4) —
  plus `product-set-item` (27,423) in `completion[]`. `gift` lines are priced `0.00`;
  the two discount types are negative. **`service`** is undocumented and very rare (gift wrapping,
  an insurance payout) but it is real revenue and appears in the order total.
- **The order total reconciles to the line types** for **99.994%** of non-cancelled orders
  (93,037 of 93,043 checked). The six exceptions are four `service` lines and **two orders where
  Shoptet's own header total disagrees with its lines** (`2020000297` by −50, `124002928` by −39).
  Prefer the header `price` over summing lines.

### 3.10 `completion[]` — what is actually in it

`completion[]` is **not** just the set components. It mirrors every `items[]` line (same `itemId`)
and *additionally* carries the `product-set-item` component entries. A mirror that stores
`completion[]` wholesale duplicates every ordinary product line.

Component entries:

- carry **no price at all** — no `itemPrice`, no `unitPrice`. Revenue for a set exists only on the
  `product-set` line in `items[]`, so component-level revenue cannot be derived.
- their `itemId` is the **catalogue** item id (e.g. `710`), not an order-line id, and repeats
  across orders. It is not a usable key.
- `parentProductSetItemId` matches the parent `product-set` line's `itemId`.
- `amount` is already the order total (per-set quantity × set count) — see the warning in §3.3.

### 3.11 GET /api/orders/snapshot — blocked without webhook infrastructure

```
GET /api/orders/snapshot
→ 403 {"errorCode":"required-webhook-registration",
       "message":"Webhook for job:finished is not registered."}
```

Confirmed 2026-09-22 on **both** the production (269953) and test (780175) stores, and
`GET /api/webhooks` returns zero registered webhooks on both. The endpoint is **not** a
202 + pollable `jobId` contract like `GET /api/orders/history/snapshot` — it refuses outright
until a `job:finished` webhook exists, which needs a publicly reachable endpoint Shoptet can POST
to. Same restriction as `GET /api/products/snapshot` (§4.3) and `GET /api/pricelists/{id}/snapshot`.

**A full-history export therefore has to be paged**: `GET /api/orders` windowed by creation time
to enumerate codes, then one `GET /api/orders/{code}` per order for the line items.

### 3.11a Customer-care order lookup: endpoints relied on (2026-12-15, ANE-13)

The MCP order lookup (`ShoptetCustomerOrderSource`, `docs/processes/module-customer-orders.md`) makes
**GET calls only**, using shapes already documented here:

| Call | Section | How the lookup uses it |
|---|---|---|
| `GET /api/orders?email=&itemsPerPage=50&page=` | §3.8 | `email` is an exact, case-insensitive match. Heblo re-checks every returned `email` anyway and caps the scan at 4 pages. The list is not ordered, so Heblo sorts by `creationTime`. |
| `GET /api/orders/{code}` | §3.9 | Status, `paid` (nullable), `price.withVat`/`currencyCode`, `paymentMethod.name`, `shipping.name`, `items[]`. A 404 means no order. |
| `GET /api/orders/{code}/history?system=true` | §7 | Only entries with `system: true` **and** text exactly matching Shoptet's status-change line `Stav objednávky změněn na "<status>"` are kept. Every other entry is dropped, because the `system` flag alone does not exclude internal remarks (see below). |
| `GET /api/shipments?orderCode=` | §11 | Packages of non-dead shipments (`canceled`, `cancel_requested`, `deleted` and `request_failed` are excluded), with `trackingNumber`/`trackingUrl`. A 404 means no shipments. |

**Verified on test store 780175 (2026-12-16, ANE-18):** a remark posted with
`POST /api/orders/{code}/history` and `{"data":{"text":"…","type":"system"}}` comes back from
`GET /api/orders/{code}/history` (unfiltered and with `?system=true`) as `system: true, type: "system"`. The
author is the API token's name (`Private API: <name>`), the same as for status changes made through the API.
So **the `system` flag, `type` and `user` cannot tell an internal remark from a real status change.**
`?system=true` does filter (with `?system=false` the same order returned nothing), but it filters on that same flag.
Shoptet also writes `Informační e-mail "<subject>" odeslán na <customer e-mail>` as a system entry.
That's why the customer-order lookup allowlists only the exact status-change text (Czech admin language, as on anela.cz)
and drops everything else. If Shoptet changes that wording, the history comes back empty rather than leaking notes.

### 3.12 GET /api/orders/changes — the edit/delete log

```
GET /api/orders/changes?from=<ISO8601 with offset>&page=1&itemsPerPage=1000
→ { "data": { "changes": [ { "code", "changeTime", "changeType" } ], "paginator": {...} } }
```

- `from` is required (400 `missing-parameter` without it), same date-time format rules as §3.8.
- `changeType` is `edit` or `delete`. Optional `changeType` query parameter filters to one.
- `itemsPerPage` max is **1000** here, unlike the 50 on `/api/orders`.
- Only an order's **last** change is listed, so a code never appears twice.
- **Guaranteed history is 30 days**; older entries are pruned.
- **A newly created order IS reported, with `changeType: "edit"`.** The documented values are only
  `edit` and `delete`, which reads as though creations were excluded — they are not. Verified on
  the production store 2026-09-22: of 26 orders whose `changeTime` still equalled their
  `creationTime` (never touched after being placed), all 26 appeared in the log; and of 133 orders
  created since 2026-09-21, all 133 appeared. A consumer therefore does **not** need a
  `GET /api/orders?changeTimeFrom=` listing to catch new orders (the orders mirror still unions
  one in, purely as a safety net against this undocumented behaviour changing).

This is the only way to learn that an order was **deleted** — a deleted order simply stops
appearing in `GET /api/orders`, so a change-time listing can never notice it.

### 3.13 Sales channels and order sources — how MO / VO / prodejna are actually separated

`GET /api/sales-channels` (production anela.cz, 2026-09-22):

| id | guid | name | type |
|---|---|---|---|
| 3 | `0199be14-cf30-7071-8002-7ac7a4338548` | E-shop | `online_store` |
| 6 | `0199c897-3102-7d13-8552-6f5470438844` | Heureka | `system` |
| 9 | `0199c897-3102-7d13-8552-6f6125e494c6` | Aukro | `system` |
| 12 | `0199c897-3103-7790-be2a-e22a0ff80bb2` | Admin | `system` |
| 13 | `019eab6a-7f98-716f-889c-f99d15219194` | anela.cz | `in_store` |
| 25 | `019eab6a-8025-72f2-bb38-900d72f97a9f` | Trhy | `in_store` |

`GET /api/orders/sources` returns 45 sources; the store-specific positive ids are
`10` (Pepi), `25` (Trhy) and `1000` (Sdilena) — the in-store cash registers.

**`salesChannelGuid` does NOT separate retail from wholesale.** VO orders carry the same E-shop
channel guid as retail ones, the top-level `company` field is `null` even on company orders, and
`GET /api/eshop?include=salesChannels` is not a valid include. The store's
`settings.wholesaleSplitActive` is `true`, and the split shows up as **separate shipping methods**:
`GET /api/eshop?include=shippingMethods` returns `retail` and `wholesale` groups with different
GUIDs for the same carrier (§7). A wholesale customer can only pick a wholesale method, so
**the shipping GUID is the wholesale marker.**

Caveat: that endpoint returns only the methods active **today** (3 wholesale, 8 retail as of
2026-09-22). The retired VO methods still present on historical orders cannot be rediscovered from
the API and are listed in §7 — keep that table current, it is the source of truth for the
historical VO set.

Prodejna is simpler: **`cashDeskOrder = true`**, which is also true for every order on the two
`in_store` channels. One further channel guid appears on ~1% of cash-desk orders between 2025-03
and 2026-05 — `019eab6a-7fed-7021-a070-45c5424398cc` — which `GET /api/sales-channels/{guid}`
reports as `sales-channel-not-found`; a deleted register. `cashDeskOrder` covers it anyway.

Order-count check against the whole history (96,584 orders, `shippingGuid` filter per method):
2,873 use a wholesale method, ~88,573 a retail one, and ~5,138 have no shipping method at all
(overwhelmingly cash-desk orders).

### 3.14 Rate limiting

Responses carry `x-ratelimit-bucket-filling: <used>/200`, which in practice stays at `1/200`
and is not a usable signal.

Measured on the live production store, 2026-09-22:

| Pattern | Result |
|---|---|
| Sequential, ~3.9 req/s, 60 calls | 60 × 200, no 429 |
| 4 parallel connections, ~15.7 req/s, 40 calls | mixture of 200 and **429** |

A long-running reader should stay at or below ~4 req/s sequentially and back off exponentially on
429. The token is shared with Heblo's packing and expedition flows, so a bulk read during business
hours eats into the same budget as the people in the warehouse.

**How Heblo handles it (#4545).** Every Shoptet REST adapter client (orders, shipments, stock,
products, invoices, customers, price lists) and the `shoptet_raw` sync queue on one process-wide
`ShoptetApiThrottle` (`ShoptetOrdersSync:RequestsPerSecond`, default 3). A 429 pushes that shared
throttle out, so every caller backs off together. The clients without their own resilience handler
retry **429 only**, up to 3 times. Shoptet rejects a rate-limited request without processing it, so
re-sending a POST or PATCH is safe there. A `Retry-After` header is honoured (capped at 30 s) when
present. Whether Shoptet actually sends `Retry-After` on 429 has **not been observed yet**; without
it the retry uses exponential back-off from 1 s, and the throttle backs off 2 s. Observed
2026-10-21 08:19–08:35 UTC: 15 × 429 from a burst that included a per-product
`GET /api/orders?productCode=…&creationTimeFrom=…` scan. Before this change those 429s failed 7
packing requests with 500/503.

### 3.15 GET /api/customers — actual response shape

§4.2 described this as speculative. Verified 2026-09-22:

```
data.customer = {
  guid, changeTime, creationTime, remark, priceRatio, birthDate, disabledOrders,
  billingAddress { company, fullName, street, houseNumber, city, district, additional,
                   zip, countryCode, regionName, regionShortcut, companyId, taxId, vatId,
                   vatIdValidationStatus },
  deliveryAddress [ { guid, company, fullName, street, ..., isDefault } ],   // an ARRAY
  customerGroup { id, name },
  priceList { id, name },
  remarks [ { id, rating, remark } ],
  accounts [ { guid, fullName, email, phone, mainAccount, authorized, emailVerified } ],
  adminUrl
}
```

Notes: `deliveryAddress` is an array, not an object. There is **no top-level `email`** — the
address is on `accounts[]`. `priceList.id` 38/39 are the wholesale lists on anela.cz.
`GET /api/customers` (list) exists — 11,209 customers — but returns only
`guid, changeTime, billCompany, billFullName, creationTime, adminUrl`; price list and customer
group need a per-customer detail call.

### 3.16 Guest checkout dominates — what that means for customer identity

Sample of 280 order details spread across the whole history (2026-09-22):

- **69% have no `customerGuid`** (guest checkout).
- **5% have no `email`** — all of them cash-desk orders.
- 279/280 CZK, 1 EUR.

Anything that needs a customer identity across orders has to key on the e-mail address, not on
`customerGuid`.

### 3.17 Order items — add / change / delete (probed 2026-10-12, test store 780175, issue #4480)

The OpenAPI spec has had order-item endpoints for a long time (tag *Order items*, announced
2021-11 as [Order items modification](https://developers.shoptet.com/order-items-modification/));
earlier versions of this doc wrongly said there was no way to edit order items. Probed with three
throw-away orders (`TEST-VSWAP-1..3`, codes `126000042..44`) using plain product `OCH001030`/
`SER002030` and the product set `SA014030` (= `SER003030` + `SER004030`). Stock read before/after
each call with `GET /api/stocks/1/supplies?code=`.

**`POST /api/orders/{code}/item`** — add a line. Body `{"data":{...}}`, `additionalProperties: false`,
only `itemType` required (`product`, `product-set`, `service`, `bazar`, `volume-discount`,
`discount-coupon`, `gift`). Numbers are strings (`"amount":"2"`, `"unitPriceWithVat":"1770.00"`,
`"vatRate":"21"`, `"priceRatio":"0.9000"`). Returns **201** with the full order (`data.order`).
- Adding `{"itemType":"product-set","code":"SA014030"}` behaves exactly like a set bought on the
  web: the set components appear in `completion[]` as `product-set-item` lines linked by
  `parentProductSetItemId`, **component stock is deducted** (`amount` down, `claim` up by
  amount × qty), name/guid/weight are loaded from the set, and the order total is recomputed.
- The price sent wins over the catalogue price; `priceRatio` (line discount) is kept.
- Query params `suppressStockMovements` / `suppressProductChecking` exist (spec) — not exercised.
- Works in status `-1 Nová` and `-2 Vyřizuje se`, and also after an invoice was issued (below).

**`DELETE /api/orders/{code}/item/{id}`** — remove a line, no body. Returns **200** with the full
order. **Stock of the removed line is returned** (`amount` up, `claim` down). A deleted
`product-set` line takes its `product-set-item` completion rows with it and returns the
component stock. 409 `order-item-withdrawal-present` if a withdrawal was requested for the item.

**`PATCH /api/orders/{code}/item/{id}`** — change a line. Same body shape as POST (no
`suppressStockMovements`; has `suppressProductGuidCheck`).
- Changing **`amount`** on the same product moves stock by the delta (verified: 1 → 2 deducted 1 more).
- Changing **`code` and/or `itemType`** (`product` → `product-set`) returns **200 and only relabels
  the line**: `code`/`itemType` change, but `name`, `productGuid`, `weight` stay those of the old
  product (sending `productGuid`/`name` too changes nothing), **no `product-set-item` rows are
  created in `completion[]`**, and **no stock moves** (old product stays deducted, set components
  untouched). Worse, when the order is later deleted, Shoptet returns stock according to the
  **new** code — it credited the set components (never deducted) and never returned the old
  product. **Never use PATCH to swap one product for another**; use POST (new) + DELETE (old).
- The spec documents 422 `invalid-order-item-type-change` for some type changes
  (e.g. `product` → `discount-coupon`); `product` → `product-set` is *not* rejected.
- 409 `record-already-changed` — "Order has been changed before update".

**No multi-item / transactional endpoint exists**, so swapping a line is always two calls. Order
them POST-new then DELETE-old: a failure in between leaves a detectable duplicate (old + new line)
rather than a lost line. Item edits are **not** written to the order history
(`GET /api/orders/{code}/history` shows only status changes) — log your own remark if you need a trail.

**Invoices follow item edits.** After `POST /api/orders/{code}/invoice` (body `{"data":{}}` — an
empty body is rejected with 422 "Missing request data"), adding and then deleting an order line
was reflected in `GET /api/invoices/{code}` items and total each time (verified on the test store,
order in `-2`). An order with an invoice cannot be deleted (409 `order-documents-present`), and
invoices cannot be deleted through the API (`DELETE /api/invoices/{code}` → 400
`unsupported-http-method`).

**Used in production by `job-create-missing-invoices`** (2026-10-14): a daily job issues an invoice
for every -3 order created since 2026-01-01 with `price.withVat > 0` and no invoice (detected by
diffing against `GET /api/invoices` `orderCode`s, since the order API exposes no invoice link).
The invoice is dated the day of the POST. The duplicate-POST error is still unrecorded.

**An order without a billing method cannot be invoiced as-is** (production, 2026-10-14): order
`126013625`, created in the admin (`source.id -2`) with `billingMethod: null` and
`paymentMethods: []`, got **422 `invalid-request-data` – "Unknown billingMethodId provided."**
The POST body accepts an optional `billingMethodId` (spec: "Defaults to order's"; code list
*Invoice billing methods*, 1 dobírka / 2 převodem / 3 hotově / 4 kartou), so such an order could be
invoiced by passing one. The order list does not return `billingMethod`; only `GET /api/orders/{code}` does.

The line `remark` sent on POST is stored and returned as `items[].remark` — usable as a marker on
lines a robot added.

**Order codes of deleted orders are reused.** After `DELETE /api/orders/126000044` the next
`POST /api/orders` got code `126000044` again (test store). Never treat an order code as a
permanent identity across a delete.

`completion[]` `product-set-item` rows carry an `itemId` that is **not** an order-line id (it looks
like the set-definition row id, e.g. `1316`, `2840`, shared across orders) — never pass it to the
item endpoints; use the parent `product-set` line's `itemId`.

Order status flags from `GET /api/orders/statuses` (test store) — `changeOrderItems` is the
"change status of items in the order" flag, not a permission to edit items.


---

## 4. Customers API

> **Verified 2026-09-22 — see §3.15 for the real response shape.** The speculative fields below
> were close but not exact: `deliveryAddress` is an array, and there is no top-level `email`
> (it lives on `accounts[]`).

### 4.1 Endpoints

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/customers/{guid}` | Get customer by GUID |

### 4.2 Known fields (speculative — superseded by §3.15)

Response shape assumed to follow Shoptet conventions:
- `data.customer.guid` — customer GUID
- `data.customer.email` — customer email
- `data.customer.fullName` — full name
- `data.customer.customerGroup.name` — customer group name
- `data.customer.priceList.name` — price list name
- `data.customer.billingAddress` — billing address with `street`, `city`, `zip`, `countryCode`

---

## 5. Products API

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/products` | List products (paginated, default 20, **max `itemsPerPage` 1000** — verified 2026-11-01, see §4.1) |
| `GET` | `/api/products/{guid}` | Get single product detail |
| `GET` | `/api/products/code/{code}` | Get single product detail by variant code (verified 2026-11-01, see §4.2.1) |
| `GET` | `/api/products/flags` | Flag catalogue (see §4.5) |
| `GET` | `/api/products/snapshot` | Blocked: 403 `required-webhook-registration` (see §4.3) |

**`include` sections:** Only `images` is supported on the list endpoint. **`variants` and `productVariants` are NOT valid include values and return 400.**

### 4.1 GET /api/products (list)

Returns paginated product list — **does not include variants**. `itemsPerPage` works up to **1000** (verified live 2026-11-01 on production and the test store; an earlier note of "max 50" was wrong for products). Production anela.cz has **206 products** (136 visible, 70 hidden) and the list includes hidden ones, so a single page covers the whole catalogue; still paginate (`page`) defensively. The `flag={code}` filter is documented in §4.5.

### 4.2 GET /api/products/{guid} (detail)

Returns the full product including a `variants[]` array with `code` fields — **no `include` needed**:

```json
{
  "data": {
    "guid": "...",
    "name": "Ochráním zadečky",
    "isVariant": true,
    "variants": [
      { "code": "OCH001030", "stock": "120.000", "price": "190.00", ... }
    ]
  }
}
```

### 4.2.1 Product images (`include=images`) — verified live 2026-10-29

Read-only GETs against the **test store (780175)** (181 products, 444 variants, 614 images).

- **List:** `GET /api/products?include=images` adds a `mainImage` object per product only (not the whole gallery).
- **Detail:** `GET /api/products/{guid}?include=images` adds `images[]` (the full gallery). Without the include, the detail response has **no** image keys at all.
- **Image object fields:** `name` (original file name, e.g. `66-7.jpg`), `seoName`, `cdnName` (signed CDN name incl. size query), `signedCdnNames[]` (`{type, name}`), `priority` (1 = first), `isMainImage`, `description` (alt text), `gallery` (`"shop"`), `changeTime`. `signedCdnNames` types: `big` (1024px), `detail` (423px), `detail_small`, `category`, `related`, `admin_detail`, `detail_alt_1`.
- **Public URL:** `https://780175.myshoptet.com/user/shop/{orig|big}/{seoName}` returns 200 `image/jpeg` without auth. `cdn.myshoptet.com/usr/780175.myshoptet.com/...` answers 301 to an HTML page for the same file, so do not use it directly.
- **Admin numeric id is not in the API.** The `id` in `/admin/produkty-detail/?id=66` appears only as the image file-name prefix (`66-7.jpg`); product responses carry `guid` only.
- **Lookup by code: use the detail endpoint, not the list.** On the list, `code` and `query` are rejected with 400 `Unsupported query parameters found`. But `GET /api/products/code/{code}` exists (verified 2026-11-01, spec + live test store) and returns the same product detail as `/api/products/{guid}` for any of its variant codes — no N+1 matching over `variants[].code` needed.
- **Detail fields per variant (verified 2026-11-01, test store):** `code`, `name`, `image` (the variant's own image; the CSV `image` column is the product main image, so the API is more precise), `weight` (**kg, decimal string with a dot**, e.g. `"0.035"`; `"0.000"` occurs, e.g. `OCH001001B`), `width`, `height`, `depth`, `atypicalShipping`, `ean`, `perStockAmounts[].location`.
- **Detail `include` values:** `include=images` adds `images[]` (each with `name` + `seoName`); `include=flags` adds `flags[] {code, title, dateFrom, dateTo}`. Flags in the detail are what is *configured* (including expired validity) — see §4.5 for the "in effect now" semantics of the list filter.
- **Production data quality (CSV, 2026-11-01):** all dimensions are `0`, `atypicalShipping` is `0` for every row, and 34 rows have no weight. Treat `0` weight as "unknown".
- **Bulk reads must be sequential.** The full export (list + 181 detail calls) hit 429 with 6 parallel workers; one call at a time with a back-off retry on 429 completed, consistent with the guidance in §3.14.

### 4.2.2 Variant unit and measure unit (spec + live reads 2026-11-05, test store)

Admin *Ceník → Jednotka* maps to fields on each **variant**, written with `PATCH /api/products/code/{code}` (or `/api/products/{guid}`, or `/api/products/batch` for JSONL bulk):

| Admin field | API field |
|---|---|
| Jednotka | `unitId` on write, `unit` (name) on read; IDs from `GET /api/products/units` |
| Množství v balení | `measureUnit.packagingAmount` + `packagingUnitId` |
| Měrná jednotka | `measureUnit.measureAmount` + `measureUnitId` |
| Computed "479 CZK / 100 ml" | `measureUnit.measurePrice`, read-only |

- All four writable `measureUnit` fields are required by the schema.
- **Reads need `include=measureUnit`.** Without it the key is absent, which looks like `null` to a lenient client. Variant `name` and `parameters` likewise need `include=variantParameters`.
- **Two ID lists that do not match.** `GET /api/products/measure-units`: `ml` -10, `l` -9, `g` -7, `kg` -3, `ks` -1. `GET /api/products/units` has no `ml` and `g` is `1`. Use `measure-units` for `measureUnit`.
- **A variant `code` that does not exist creates a new variant.** Validate codes first, and send only `code` and `measureUnit` (`parameters`, if sent, replaces the whole list).
- A variant's real volume is its parameter (`Obsah`, `Hmotnost`), not the digits in its code.
- **Write verified live on the test store, 2026-11-05** (`JOL001100`, 100 ml, 440 CZK): body `{"data":{"variants":[{"code":"JOL001100","measureUnit":{"packagingAmount":"100.000","packagingUnitId":-10,"measureAmount":"100.000","measureUnitId":-10}}]}}`. A before/after diff of the product showed only `measureUnit` and `changeTime` changed, and `measurePrice` read back as `440.00`.
- **Applied on production, 2026-11-05** (192 variants): a full catalogue diff showed no other change. `measurePrice` = `price / packagingAmount × measureAmount`, for example 30 ml at 260 CZK gives `866.67` per 100 ml. Decimal amounts work (`"4.900"`).
- **Which token:** the app and this API use the `Shoptet__ApiToken` App Setting. `Shoptet--Token` and `ShoptetPay--ApiToken` in `kv-heblo-prod` both return 401 `invalid-token` here.

### 4.3 Getting all variant codes efficiently

Two ways, depending on what is needed (revised 2026-11-01; the earlier "never use N+1, use the CSV" guidance is superseded):

- **Codes + stock + location only:** one call to `GET /api/stocks/1/supplies?itemsPerPage=1000` (§4.6) lists every variant code.
- **Codes + guid, images, weight, flags:** the list (`itemsPerPage=1000`, one call) plus one detail call per product (≈206 on production) run **strictly sequentially at ≤4 req/s** (§3.14). A full sweep takes ≈ 60–70 s. Parallel sweeps hit 429. The stock CSV (pattern 46, §4.4) is the legacy source and has the problems listed there.

The `EshopStock.Code` field is the variant-level SKU accepted by `POST /api/orders`.

**Snapshot (verified 2026-11-01, test store):** `GET /api/products/snapshot` returns **403 `required-webhook-registration`** — it needs a registered `job:finished` webhook, so it is not usable without webhook infrastructure. Not used. (`GET /api/products/changes` incremental sync would be a possible later optimisation.)

### 4.3a Variant EAN = QR short URL (convention, 2026-10-15)

Anela does not use EAN-13. Every variant's `ean` field holds the QR short URL
`https://qr.anela.cz/<variant code>` (e.g. `DEO001030` → `https://qr.anela.cz/DEO001030`).
`qr.anela.cz` resolves any code dynamically (302 to the product/variant page), so no per-product
redirect is needed — only the `ean` value. Backfilled on 2026-10-15 for all 450 variants;
skipped: codes containing `/` (`1149/1`, `1300/*`) and the `TEST*` products. New products must get
the same value when created.

**Update call:** `PATCH /api/products/{guid}` with
`{"data":{"variants":[{"code":"SA001","ean":"https://qr.anela.cz/SA001"}]}}`.
Variants are matched by `code` (an unknown `code` **creates a new variant**). Sending only
`code` + `ean` leaves every other field untouched (verified by before/after diff); do not send
`parameters` unless sending the full set — omitted parameters are deleted. `ean` max length 255.
Bulk alternative: `PATCH /api/products/batch` (async JSONL job).

### 4.3b Product flags (štítky) — read and set (probed 2026-11-01, test store)

- **Definitions:** `GET /api/products/flags` → `data.flags[]` of `{code, title, system, color, showInDetail, showInCategory}`. Flags are identified by `code` (e.g. `doporucujeme`, `bestseller`, `new`), not by the numeric id shown in the admin UI. A custom flag must be created in the Shoptet admin first.
- **Read:** flags are absent from the default product detail; use `GET /api/products/{guid}?include=flags` → `data.flags[]` of `{code, title, dateFrom, dateTo}` (`null` when the flag is not time-limited). `productFlags` is not a valid include here.
- **Set:** `PATCH /api/products/{guid}` with `{"data":{"flags":[{"code":"bestseller"},{"code":"doporucujeme"}]}}` → 200. Verified by before/after diff: only `flags` (and `changeTime`) changed.
- **Always send the product's existing flag codes plus the new one.** Whether an omitted flag is removed was **not** tested; assume the array replaces the list.
- Flags are **product-level**, not variant-level: flagging one variant code flags every size of that product.
- Not yet probed: `dateFrom`/`dateTo` on write, and `PATCH /api/products/batch` for flags.

### 4.3c Product categories — read and set (verified 2026-11-01, test store 780175)

- **Read:** `GET /api/products/{guid}?include=allCategories` → `data.categories[]` of `{guid, name, parentGuid}` (no `visible`/priority). `include=categories` is invalid. The default category is the separate `data.defaultCategory` `{guid, name, visible}`. Categories are identified by GUID only; the numeric IDs in the admin/sheet are not exposed (match by name path via `GET /api/categories`, `parentGuid`).
- **Set:** `PATCH /api/products/{guid}` with `{"data":{"categoryGuids":["<guid>",…],"defaultCategoryGuid":"<guid>"}}` → 200.
- **`categoryGuids` REPLACES the whole list** (25 → 17 on a product: exactly the sent set, nothing merged, nothing else changed besides `changeTime`). To remove a category send the current list minus it; to add, current plus it. Always read the current list first.
- Confirmed on the live store (269953) for 42 products; no other product field changed. **Exception:** changing `defaultCategoryGuid` regenerates `url` and every `variants[].url` (the URL path follows the default category); the old URL answers 301 to the new one (checked for one product).
- Hidden categories are listed in `allCategories` like any other and can be kept or removed the same way. Nothing was added to a hidden category.
- Not tested: default category absent from the list, `PATCH /api/products/batch` for categories. A concurrent update returns `423 concurrent-categories-update` (retry).

### 4.3d Product filtering parameters (filtry) — read and set (verified 2026-11-01, test store 780175 then live 269953)

- **Definitions:** `GET /api/products/filtering-parameters` → `data.filteringParameters[]` of `{id, code, name, displayName, priority, values[{id, valueIndex, name, priority, color, image}]}`. Parameters are identified by `code` (`typ-pleti`, `stav-pleti`, `problem`, `vekova-kategorie`, `konzistence`, `bez-eo`, `vegan`, `darek-pro-koho`). Note `problem` has displayName "Na co se hodí". Values are created/edited with `POST|PATCH /api/products/filtering-parameters/{code}[/{valueIndex}]` (not used).
- **Read a product:** `GET /api/products/{guid}?include=filteringParameters` → `data.filteringParameters[]` of `{code, name, displayName, values[…]}` with only the values assigned to the product (the `/api/eshop` include does not support it).
- **Set:** `PATCH /api/products/{guid}` with `{"data":{"filteringParameters":[{"code":"typ-pleti","values":["normalni","sucha"]}]}}` → 200.
  - **Values are the value CODE (`valueIndex`)**, not the display name; a name returns `422 Unknown filtering parameter value with code "Normální"`. The spec's example looks like a name — it is not.
  - **The whole list is REPLACED.** Sending one parameter deletes the product's other parameters. Always send every parameter of the product, read first. Omitting a parameter removes it; `values: []` is rejected (`422 minimum of 1 items`).
  - An unknown `valueIndex` is a 422; a value must already exist in the definitions.
- Value codes differ per store (`pro-vsechny-druhy-pokozky` vs the live code for "Všechny typy pokožky"): resolve names to codes from that store's definitions.
- Verified on live for 55 products; nothing else on the product changed (`changeTime` aside).
- `categoryGuids` / `defaultCategoryGuid` (§4.3c) and `filteringParameters` can be sent in the **same** `PATCH` (verified on 56 sets and gift packages; each part keeps its own replace semantics). Sets / BAL products are located by **variant code** (`data.variants[].code`), their names are not unique.

### 4.4 Stock listing — resilience characteristics

> **Update 2026-11-01:** the stock CSV (pattern 46, `StockClient:Url`) is retired. `ShoptetStockClient.ListAsync` now reads `GET /api/stocks/{stockId}/supplies?itemsPerPage=1000&page=N` (all pages) and maps `amount` -> stock and `location` -> location; the resilience policy below (pipeline `shoptet-stock`) is unchanged and now wraps these API calls, which the dependency tracker does record. Parity check against the test store before the switch: CSV vs supplies, 444/444 codes equal in stock and location. The text below describing the CSV host, token redaction, encoding and column layout is historical.

The stock CSV export URL was configured via `StockClient:Url` and **is not** on `api.myshoptet.com` — it is the per-store CSV export host (e.g. `https://<store>.myshoptet.com/action/...`). Two consequences:

- The dependency tracker (which targets `api.myshoptet.com`) does **not** record these calls. Failures must be queried by exception name (`System.Net.Http.HttpRequestException` with `outerMethod contains "ShoptetStockClient.ListAsync"`).
- The URL contains an access token as a query parameter (e.g. `?token=...` / `?hash=...`). Logging code redacts `token`, `hash`, `key`, `apiToken`, `access_token` keys to `***`.

**Encoding:** `windows-1250`. **Delimiter:** `;`. Parsed via `CsvHelper` with `StockDataMap`.

**Observed transient failure rate (baseline):** ~1.1 `HttpRequestException` / day across all callers (telemetry window 2026-06-05 → 2026-06-12).

**Resilience policy (HTTP layer, registered on the `IEshopStockClient` HttpClient, pipeline `shoptet-stock`):**

| Property | Value | Configurable via |
|---|---|---|
| Per-attempt timeout | 8s (default) | `StockClient:TimeoutSeconds` |
| Max retry attempts | 3 (default) | `StockClient:MaxRetryAttempts` |
| Retry base delay | 1s exponential + jitter | `StockClient:RetryBaseDelaySeconds` |
| Retry triggers | `HttpRequestException`, 5xx, 408, 429, `TimeoutRejectedException`, `OperationCanceledException` (only when caller's token has **not** requested cancellation) | — |
| Outer `HttpClient.Timeout` | `TimeoutSeconds × (MaxRetryAttempts + 1) + 5` | derived |

Worst-case wall clock with defaults: ≈ 8 + 1 + 8 + 2 + 8 + 4 + 8 ≈ 39 s — but `CatalogDataRefreshService` invocations are wrapped by `CatalogResilienceService` whose 30 s pipeline timeout will surface first. Tune `TimeoutSeconds` down if the outer pipeline still aborts retries; raise it for ad-hoc callers that do not use the outer pipeline.

**Caller-side wrapping:** Both `CatalogDataRefreshService.RefreshEshopStockData` and `ProductPairingDqtComparer.CompareAsync` wrap `ListAsync` with `ICatalogResilienceService` for circuit-breaker + outer-timeout semantics. New callers must follow the same pattern.

#### 4.4.1 Pattern 46 column layout and known defects (verified 2026-11-01, production + test store)

The catalog e-shop data comes from CSV **pattern 46** (`StockClient:Url`), read every 5 minutes and mapped by **fixed column index** (`StockDataMap`).

- **Variant parameter columns:** columns 11–24 are `variant:*` parameter columns (e.g. index 15 is `variant:Obsah` — a variant parameter, *not* a "name suffix"). `stock` is index 25 and every column after it follows.
- **Shift risk:** adding a new variant parameter in the Shoptet admin inserts a column in that block and silently shifts `stock` and everything after it. Index-based mapping then reads the wrong fields with no error.
- **Weight bug (decimal comma):** the CSV writes weight in kg with a **decimal comma** (`0,035`). CsvHelper 32.0.2 with `InvariantCulture` reads the comma as a thousands separator: `0,035` → `35`, `0,1` → `1`, `0,25` → `25`, `0,99` → `99`. On production **181 of 446** rows with a weight are wrong by ×10 or ×100. Consumers treat `GrossWeight` as grams (`CatalogPackingProductSourceAdapter.WeightGrams`; `GetWarehouseStatisticsHandler` divides by 1000), so the corrupted values reach packing and statistics. The API returns weight with a dot (§4.2.1), which avoids this.
- **Stock parity with the API:** CSV `stock` equals API supplies `amount`, and CSV `stockLocation` equals API `location`, for 457/457 codes (production) and 444/444 (test store) — see §4.6.
- **`image` column** is the product main image, not the variant's own image (§4.2.1).
- **`pairCode`** is a CSV-only column and has no API equivalent — see §4.8.
- **Pattern 90** (full export incl. all flag columns, `…FlagActive=1`) is downloaded nightly into blob `shoptetexport` by `ProductExportDownloadJob` (10/10 `Success` in 10 days to 2026-11-01); nothing reads the archive. See "Product Export Download" below.

### 4.5 Product flags — `GET /api/products/flags` and `?flag=` (verified 2026-11-01, production + test store)

- **Catalogue:** `GET /api/products/flags` returns `data.flags[] {code, title, system, color, showInDetail, showInCategory}`. Production has **12** flags (matching the 12 flag columns in the admin screen): `--darek` (+ TAJNÝ DÁREK), `action` (AKCE, `system: true`), `bestseller`, `custom1` (VÝPRODEJ), `custom3` (NOVÉ SLOŽENÍ), `darkove-baleni-zdarma`, `doprava-zdarma`, `chlazena-doprava_`, `new` (NOVINKA), `tip` (DÁREK K NÁKUPU), `v-sade-vyhodneji`, `vyhodna-cena`.
- **Filter:** `GET /api/products?flag={code}&itemsPerPage=1000` returns the products for which the flag is **in effect now** (honours `dateFrom`/`dateTo`).
- **Semantics differ from CSV pattern 90.** `FlagActive=1` in the CSV means the flag is *configured*, including expired ones. Example (production): for `new` the CSV lists 4 products, 3 of them expired on 2019-10-31, while the API filter returns only the 1 still valid. `bestseller` 12 = 12 and `custom1` 1 = 1 match. Use the API filter when the question is "is the product flagged right now".
- **Level:** flags are **product-level** (the CSV repeats them on every variant row). Detail `include=flags` returns the configured flags with their validity dates (§4.2.1), i.e. the CSV-like semantics, not the "in effect now" one.
- The filtered list items are plain product-list items (`guid`, `name`, `visibility`, `url`, …); there is one list call per flag (12 calls), sequential per §3.14.

### 4.6 Bulk supplies as the stock source (verified 2026-11-01, production + test store)

`GET /api/stocks/1/supplies?itemsPerPage=1000` (field semantics in §8.6) returns `code`, `productGuid`, `amount`, `claim`, `location` for **every variant in one call**. Compared with the stock CSV (pattern 46) on the same day: the code sets are identical, **CSV `stock` == API `amount` and CSV `stockLocation` == API `location` for 457/457 codes (production) and 444/444 (test store)**. So the CSV is not needed for stock or location. `location` may be `null`; `amount` is a decimal string. Paginate with `page` if a store ever exceeds 1000 variants.

### 4.7 Image URL base via image cuts (verified 2026-11-01, test store)

`GET /api/eshop?include=imageCuts` returns the image cut definitions; the cut `orig` carries `urlPath` = `https://<shop-host>/user/shop/orig/`. Public image URL = `urlPath` + the image `seoName` (from `include=images` on the detail, or the variant `image` name) — serves `200 image/jpeg` without auth. This confirms the pattern in §4.2.1 and removes the need to hard-code the shop host.

### 4.8 `pairCode` is not in the API (verified 2026-11-01)

- `pairCode` does **not exist** in the OpenAPI spec or in any live product response.
- In production, all 335 non-empty CSV `pairCode` values are **numeric Shoptet group ids** (`8`, `21`, …; e.g. `75` for `DOP028001`), not ERP codes.
- `ProductPairingDqtComparer` treats `PairCode` as an ERP code. Confirmed against stored results: the production `ProductPairing` DQT run on 2026-11-01 reported **388 mismatches, 335 of them `MissingInErp|PairCodeUnresolved`** — i.e. every CSV row that has a `pairCode`, because the numeric id is resolved as if it were an ERP code. The check is therefore already broken for these rows and carries no signal.
- Decision for the CSV replacement: `PairCode` is dropped (no API source).

### 4.9 Rate limiting for product sweeps

Sequential ≈4 req/s is safe; parallel ≥4 connections hits 429. The token is shared with packing/expedition. A full products sweep (1 list + ~206 details, or + 12 flag calls + 1 supplies call) at ≤4 req/s takes ≈ 60–70 s. Details in §3.14.

### 4.10 Recreating a deleted product from the test store (done live 2026-11-11, BAL0002M)

Used to restore BAL0002M on production after an accidental delete. The test store (780175) is a **drifted** clone of production: GUIDs of categories, products and brands that existed at clone time are shared, and the related-product and category GUIDs from the test copy were valid on prod as-is. Entities created on prod after the clone do not exist on the test store, so verify each GUID with a prod GET before sending. Filter **parameter** codes match, but **value** codes can differ per store (§4.3d). Map each value by `name` to the prod `valueIndex` from prod `GET /api/products/filtering-parameters`. Some values do not exist on prod at all (`problem: na-suche-rty`). A value code that exists on both stores with a different meaning is accepted silently; only an unknown code is a 422.

Order of calls:

0. Confirm `GET /api/products/code/{code}` on **prod** returns 404, so you don't create a duplicate of a product that still exists or was already restored.
1. `GET /api/products/code/{code}?include=images,allCategories,filteringParameters,flags,descriptiveParameters,surchargeParameters,relatedProducts,alternativeProducts,gifts,relatedFiles,relatedVideos,perPricelistPrices` on the test store.
2. `POST /api/products` → `201`, response `data.product` (not `data`). Sending the old `indexName` gives back the **same URL** as the deleted product.
   - A single-variant product **rejects `variants[].visible`** (`422 It is not possible to set "visible" for non-variant product`); use product-level `visibility`.
   - `variants[].stocksLocations[].amount` must have **3 decimals** (`"0.000"`); `"0"` is a 422. Stock is created at that amount. Restore the real quantity afterwards through stock movements (§8.3 / §8.7) or the normal sync.
   - `vatRate` is not in the create schema; the e-shop default (21 %) was applied. If the original rate differed, correct it with the `vatRate` item field of `PATCH /api/pricelists/{id}`.
   - No purchase price in the create schema — set it afterwards via `PATCH /api/pricelists/1` `{"data":[{"code":"…","price":{"buyPrice":"…"}}]}` (default price list only).
3. `PUT /api/products/{guid}/relatedProducts` `{"data":{"relatedProducts":[{"guid":…}]}}` (sync, 200; replaces the list).
4. Images: `POST /api/products/{guid}/images/shop` with `sourceUrl = https://780175.myshoptet.com/user/shop/orig/{seoName}` (public, no auth), plus `priority` and `description` from the step-1 `images[]` so the gallery order and alt texts match. Register a placeholder `job:finished` webhook first (`POST /api/webhooks`, any URL) and delete it afterwards (`DELETE /api/webhooks/{id}`); see *Product images API*. The call returns `202 {jobId}`; poll `GET /api/system/jobs/{jobId}` (it completed in 0.2 s). Images get new names on prod. On this single-variant product the variant photo was set to the new main image automatically; for a multi-variant product re-point `variants[].image` via `PATCH /api/products/{guid}` using the new names.
5. Compare the prod product against the step-1 copy for every other include (`allCategories`, `filteringParameters`, `flags`, `descriptiveParameters`, `surchargeParameters`, `alternativeProducts`, `gifts`, `relatedFiles`, `relatedVideos`, `perPricelistPrices`) and set what is missing. Categories, flags and filters have replace semantics (§4.3b–d). Prices on non-default price lists and any `actionPrice` go through `PATCH /api/pricelists/{id}` (amounts as strings with exactly 2 decimals).

Not recoverable this way: reviews (`voteCount`), order/sales history, and the product's old GUID (a new one is issued).

---

## 6. ShoptetPay API

Base URL: `https://api.shoptetpay.com`

### 4.1 Payout Reports

| Method | Path | Description |
|---|---|---|
| `GET` | `/v1/reports/payout` | List payout reports (filter: `dateFrom`, `dateTo`, `types`, `limit`) |
| `GET` | `/v1/reports/payout/{id}/abo` | Download payout report as ABO file |

**Date format:** `yyyy-MM-dd` (not ISO 8601 round-trip).

**PayoutReportDto fields:** `id`, `currency`, `type`, `serialNumber`, `dateFrom`, `dateTo`, `createdAt`

---

## 6. Existing Project Integration Points

### 5.1 Adapter: `Anela.Heblo.Adapters.ShoptetApi`
Location: `backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/`

- `ShoptetPayBankClient` — implements `IBankClient` for ShoptetPay payout downloads
- `ShoptetPaySettings` — config key: `"ShoptetPay"` (`ApiToken`, `BaseUrl`)
- Registered via `AddShoptetApiAdapter(configuration)` in `Program.cs`

### 5.2 Existing Integration Tests
- `ShoptetStockClientIntegrationTests` — validates CSV stock export parsing
- `ShoptetPriceClientIntegrationTests` — validates price client
- Tests use `[Trait("Category", "Integration")]` and `[Collection("ShoptetIntegration")]`

---

## 7. Test Environment Notes

- **No official Shoptet sandbox.** Test env is a real Shoptet store configured with test credentials.
- **`suppress*` flags are NOT accepted in the `POST /api/orders` body.** `suppressEmailSending`, `suppressStockMovements`, `suppressDocumentGeneration`, `suppressProductChecking` in the request body are rejected with 422. (`POST /api/orders/{code}/item` does declare `suppressStockMovements` / `suppressProductChecking` as query parameters — see §3.17.)
- `shippingGuid` and `paymentMethodGuid` values are **store-specific** — must be discovered at runtime via `GET /api/eshop?include=shippingMethods,paymentMethods` or configured per environment.
- Orders created for testing should use a recognizable `externalCode` prefix (e.g. `TEST-`) to allow cleanup.

---

### Test Environment Hydration (issue #444)

- **Seeding endpoint:** `POST /api/orders` — creates orders with minimal valid payload.
- **Silent status change:** per the OpenAPI spec (read 2026-10-13), `PATCH /api/orders/{code}/status` and `PATCH /api/orders/status-change` take query parameters `suppressEmailSending=true`, `suppressSmsSending=true` and `suppressDocumentGeneration=true`; without them, the e-mail / SMS / document set up on the target status is sent or generated. Setting the status an order already has is a no-op. Used by `UpdateStatusWithoutNotificationsAsync` (double-shot hold release: e-mail + SMS suppressed, documents not). Not exercised live yet.
- **Status update endpoint:** `PATCH /api/orders/{code}/status` — body shape `{"data":{"statusId":<int>}}`. Note: the property is `statusId` (flat integer), NOT `{"status":{"id":x}}` — verified against Shoptet OpenAPI spec (`additionalProperties: false` schema).
- **Internal note / history remark:** `POST /api/orders/{code}/history` — body `{"data":{"text":"...","type":"system"}}`. The `type` field is either `"comment"` (visible to customer) or `"system"` (internal). `PATCH /api/orders/{code}/notes` is for updating `customerRemark` (= `remark` in GET), `eshopRemark`, `trackingNumber`, and 6 custom fields — it is NOT for writing history entries. See section 3.6 for the full contract.
- **Read history for one order:** `GET /api/orders/{code}/history` — returns `data.orderHistory[]`. Each entry: `id` (int), `creationTime` (datetime string), `text` (string), `system` (bool — true for Shoptet-generated entries, **but also for remarks posted via API with `type: "system"`**, see §3.11a), `type` ("comment"|"system"), `user` object with `id` (email or system process ID) and `name` (human-readable name). **Author is `user.name`, NOT `author`/`createdBy`/`userName`.** Timestamp is `creationTime`, NOT `createdAt`. Optional query param `system` (bool) to filter system-only or user-only entries. Max 100 history items per order (POST returns 403 if exceeded).
- **Bulk history fetch:** `GET /api/orders/history/snapshot?orderCodes=A,B,C` — async, max 50 codes per call. Returns HTTP 202 with `data.jobId`. Poll `GET /api/orders/history/snapshot/{jobId}` until it returns a download URL. Download is gzip-compressed jsonlines (one entry per line), same schema as single-order history but extended with `orderCode` field identifying the parent order.
- **Delete endpoint:** `DELETE /api/orders/{code}`.
- **ExternalCode filter does NOT exist.** `GET /api/orders?externalCode={code}` returns 400 "Unsupported query parameters". There is no server-side filter by externalCode.
- **ExternalCode is NOT in the list response.** `GET /api/orders` (paginated list) does NOT include the `externalCode` field for each order. The field is only available via `GET /api/orders/{code}` (single order detail). The list response DOES include `email`, which can be used as a pre-filter to narrow down candidates before fetching details.
- **Guard 1:** Config key `Shoptet:IsTestEnvironment` must be `true` before any hydration call.
- **Guard 2:** `Shoptet:BaseUrl` must not contain `"anela"` (case-insensitive) to prevent running against production.
- **ShippingGuidMap:** Numeric shipping IDs (21, 6) map to UUIDs stored in user secrets under `Shoptet:ShippingGuidMap:{id}`. See mapping procedure and known GUIDs below.
- **StatusId:** Custom status IDs for EXP and PACK seed categories are store-specific and stored in user secrets under `Shoptet:StatusId:EXP` and `Shoptet:StatusId:PACK`. Discover available IDs via `GET /api/eshop?include=orderStatuses`.
- **Default order status on create:** New orders do not land in the target state — always call `PATCH /status` immediately after `POST /api/orders`.
- **ExternalCode uniqueness:** The API enforces uniqueness on `externalCode`. If you try to create an order with a duplicate externalCode you get 422 "already imported". Note: after `DELETE /api/orders/{code}`, the externalCode appears to remain reserved — the order may persist in a deleted/hidden state.

### Shipping ID → GUID mapping procedure

The picking-list URL filter uses a **numeric shipping ID** (`?f[shippingId]={id}`), while `POST /api/orders` requires a **GUID**. These must be mapped manually per store.

**Discovery command:**
```bash
curl -s -H "Shoptet-Private-API-Token: <token>" \
  "https://api.myshoptet.com/api/eshop?include=shippingMethods" \
  | python3 -c "
import json, sys
data = json.load(sys.stdin)
for m in data['data']['shippingMethods']['retail']['methods']:
    print(f\"guid={m['guid']}  name={m['name']}\")
"
```

Note: the response **does not include numeric IDs** — match by method name against the constants in `ShoptetApiExpeditionListSource.cs`.

**How to get a shipping GUID for a new/unknown method:**

1. Run the discovery command above with the production API token (from user secrets: `Shoptet:ApiToken`).
2. Find the method by name in the output.
3. Add the GUID to `ShippingList` in `ShoptetApiExpeditionListSource.cs` and to the table below.
4. To verify: place a real order with that shipping method in the store, then call `GET /api/orders/{code}` — the `shipping.guid` field must match.

**Known mappings — production store (269953 / anela.cz):**

Discovered via `GET /api/eshop?include=shippingMethods` with production API token. The response contains two channels: `retail` (B2C) and `wholesale` (VO/B2B) — each with separate GUIDs for the same logical carrier. Both are mapped so wholesale orders appear in the expedition list alongside retail orders.

**Retail (B2C) GUIDs:**

| Numeric ID | Constant | Method name | GUID |
|---|---|---|---|
| 21 | `ZASILKOVNA_DO_RUKY` | Zásilkovna (do ruky) | `f6610d4d-578d-11e9-beb1-002590dad85e` |
| 15 | `ZASILKOVNA_ZPOINT` | Zásilkovna Z-Point | `7878c138-578d-11e9-beb1-002590dad85e` |
| 385 | `ZASILKOVNA_DO_RUKY_SK` | Zásilkovna (do ruky) SK | `a6d9a6ce-0ede-11ee-b534-2a01067a25a9` |
| 370 | `ZASILKOVNA_DO_RUKY_CHLAZENY` | Zásilkovna chlazený balík (do ruky) | `34d3f7d4-166f-11ee-b534-2a01067a25a9` |
| 373 | `ZASILKOVNA_ZPOINT_CHLAZENY` | Zásilkovna Z-Point chlazený balík - ZDARMA od 1500,- | `bac58d34-166f-11ee-b534-2a01067a25a9` |
| 388 | `ZASILKOVNA_DO_RUKY_SK_CHLAZENY` | Zásilkovna SK chlazený balík (do ruky) | `75123baa-1671-11ee-b534-2a01067a25a9` |
| 487 | `ZASILKOVNA_ZPOINT_ZDARMA` | Zásilkovna Z-Point - DOPRAVA ZDARMA | `79b9ef95-5e46-11f0-ae6d-9237d29d7242` |
| 481 | `ZASILKOVNA_ZPOINT_CHLAZENY_ZDARMA` | Zásilkovna Z-Point - PLATÍTE POUZE CHLADÍTKO | `db9bf927-5e44-11f0-ae6d-9237d29d7242` |
| 6 | `PPL_DO_RUKY` | PPL (do ruky) | `2ec88ea7-3fb0-11e2-a723-705ab6a2ba75` |
| 80 | `PPL_PARCELSHOP` | PPL ParcelShop | `c4e6c287-9a85-11ea-beb1-002590dad85e` |
| 86 | `PPL_EXPORT` | PPL Export (doručení do zahraničí) | `f17a0a12-0ebe-11eb-933a-002590dad85e` |
| 358 | `PPL_DO_RUKY_CHLAZENY` | PPL chlazený balík (do ruky) - ZDARMA od 3000,- | `05ea842d-166a-11ee-b534-2a01067a25a9` |
| 361 | `PPL_PARCELSHOP_CHLAZENY` | PPL ParcelShop chlazený balík - ZDARMA od 1500,- | `0d10802f-166c-11ee-b534-2a01067a25a9` |
| 379 | `PPL_EXPORT_CHLAZENY` | PPL Export chlazený balík (zahraničí) | `de70f0e4-1670-11ee-b534-2a01067a25a9` |
| 97 | `GLS_DO_RUKY` | GLS (do ruky) | `138ec07f-0119-11ec-a39f-002590dc5efc` |
| 109 | `GLS_EXPORT` | GLS Export (doručení do zahraničí) | `c06835e6-165e-11ec-a39f-002590dc5efc` |
| 489 | `GLS_PARCELSHOP` | GLS ParcelShop | `49b79aec-0118-11ec-a39f-002590dc5efc` |
| 4 | `OSOBAK` | Osobní odběr v Dobrušce | `8fdb2c89-3fae-11e2-a723-705ab6a2ba75` |

**Wholesale / VO (B2B) GUIDs:**

These are separate GUID variants for the same carriers used in wholesale orders. Mapped to the same constants as retail.

| Constant | Method name (VO) | GUID |
|---|---|---|
| `ZASILKOVNA_ZPOINT` | Zásilkovna Z-Point | `389cea0b-40f1-11ea-beb1-002590dad85e` |
| `PPL_DO_RUKY` | PPL (do ruky) | `389ce5b4-40f1-11ea-beb1-002590dad85e` |
| `PPL_PARCELSHOP` | PPL ParcelShop (vyzvednutí na pobočce) | `83372e07-9a86-11ea-beb1-002590dad85e` |
| `PPL_EXPORT` | PPL Export (doručení do zahraničí) | `2fd96b91-1508-11eb-933a-002590dad85e` |
| `GLS_DO_RUKY` | GLS (do ruky) | `b7e787c5-011d-11ec-a39f-002590dc5efc` |
| `GLS_EXPORT` | GLS Export (doručení do zahraničí) | `bbbe7223-4ea8-11ec-a39f-002590dc5efc` |
| `OSOBAK` | Osobní odběr v Dobrušce - po dohodě | `389ce19e-40f1-11ea-beb1-002590dad85e` |

> **Note:** Wholesale has no chlazený or SK variants — those are retail-only.

**Payment method used for seeding:**

| Method name | GUID |
|---|---|
| Platba převodem | `6f2c8e36-3faf-11e2-a723-705ab6a2ba75` |

These values are stored in `~/.microsoft/usersecrets/anela-heblo-adapters-shoptet-tests/secrets.json` under `Shoptet:ShippingGuidMap:21`, `Shoptet:ShippingGuidMap:6`, and `Shoptet:PaymentMethodGuid`.

---

## 8. Stock Endpoints

Stock movements are used to update product quantities in Shoptet (stock-up and stock-down).

### 8.1 Authentication
Same `Shoptet-Private-API-Token` header as all other endpoints. No separate token.

### 8.2 List Stocks
```
GET /api/stocks
```
Returns all warehouses. Response includes `defaultStockId` (integer). Most single-warehouse
Shoptet stores have exactly one stock. Use this endpoint once to discover the `StockId` value
to configure in `Shoptet:StockId`.

### 8.3 Update Stock Quantity
```
PATCH /api/stocks/{stockId}/movements
Content-Type: application/json

{
  "data": [
    { "productCode": "AKL001", "amountChange": 5 }
  ]
}
```

- `stockId` — warehouse ID (configure via `Shoptet:StockId`, discover via `GET /api/stocks`)
- `productCode` — variant-level SKU (same as stored in `StockUpOperation.ProductCode`)
- `amountChange` — relative delta; positive = stock-up, negative = stock-down (ingredient consumption)
- Up to 300 products per call (this project sends one product per call)

**Partial failure semantics:** Shoptet returns `200 OK` even when one or more products fail;
the `errors[]` array will be non-empty. If all products fail, Shoptet returns `400 Bad Request`.
Always check `errors[]` even on 200. `ShoptetStockClient` throws `HttpRequestException` for
either case.

**No document number field.** `additionalProperties: false` on the request body — no `documentNumber`,
`note`, or `reference` fields are accepted. Movements appear in Shoptet admin with
`changedBy = "api.service-{id}@{domain}"`. Traceability is maintained in Heblo's
`StockUpOperation` table via `DocumentNumber` (BOX-/GPM-/GPD- prefix).

### 8.4 Configuration Keys

| Key | Type | Where to set |
|-----|------|-------------|
| `Shoptet:StockId` | `int` | User secrets / Azure App Service env var |

Default value is `1`. To find the correct value per environment:
```
GET /api/stocks
Authorization: see section 2
```
The response `data.defaultStockId` is the value to configure.

### 8.5 Known Constraints
- Cannot update quantities for product sets (dynamically calculated). Returns `stock-change-not-allowed` error.
- No idempotency key — duplicate PATCHes create duplicate movements. Guard in application layer via
  `StockUpOperation` state machine (unique `DocumentNumber` per operation, Submitted → Completed transition).
- `VerifyStockUpExistsAsync` is not implementable via REST (no document-number filter on `GET /api/stocks/{id}/movements`). The pre-check in `StockUpProcessingService` always returns false and is effectively a no-op with the REST adapter.

### 8.6 GET /api/stocks/{stockId}/supplies

Reads the current stock level for one or more variants. Used by StockTaking to read state before setting an absolute quantity.

```
GET /api/stocks/{stockId}/supplies
```

**Query parameters:**

| Parameter | Type | Description |
|---|---|---|
| `code` | string (optional) | Filter by variant code (SKU). Omit to return all. |
| `onlyWithClaim` | bool | When `true`, return only items with a non-zero `claim` (reserved by pending orders). |
| `changedFrom` | ISO 8601 datetime | Return only items changed since this timestamp. |
| `itemsPerPage` | int | Default and maximum: 1000. |
| `page` | int | Default: 1. |

**Response shape:**

```json
{
  "data": {
    "supplies": [
      {
        "productGuid": "...",
        "code": "AKL001",
        "amount": "42.000",
        "claim": "5.000",
        "location": "H6/M11/R13",
        "changeTime": "2026-04-14T10:00:00+02:00"
      }
    ]
  }
}
```

**Field semantics:**
- `amount` — quantity available for ordering (free stock). Returned as a string (decimal), may be `null`.
- `claim` — quantity reserved by pending/open orders. Returned as a string (decimal), may be `null`.
- `location` — warehouse location label (same as `stockLocation` in the orders API).
- `changeTime` — ISO 8601 timestamp of the last stock movement for this variant.

**Use case:** Call `GET /supplies?code={code}` before a StockTaking PATCH to confirm current state and log it for audit purposes.

### 8.7 PATCH /api/stocks/{stockId}/movements — `realStock` field (StockTaking)

The existing PATCH endpoint (section 8.3) also accepts `realStock` as an alternative to `amountChange`:

```json
{
  "data": [
    { "productCode": "AKL001", "realStock": 37 }
  ]
}
```

**`realStock` vs `amountChange`:**

| Field | Semantics | Use case |
|---|---|---|
| `amountChange` | Relative delta (positive = add, negative = subtract) | StockUp — add received goods |
| `realStock` | Absolute physical warehouse count | StockTaking — set exact physical quantity |
| `quantity` | (deprecated alias, avoid) | — |

- When `realStock` is used, Shoptet internally calculates `amount for ordering = realStock - claim`.
- Only one of `amountChange`, `quantity`, or `realStock` should be present per item in the request.
- Use `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` on the unused fields in the C# DTO so they are omitted from the serialized request body.

### 8.8 Product sets and double-shot variants in the stock CSV (verified 2026-10-12, production, read-only)

- Product sets **are** listed in the stock CSV export, with their Shoptet-computed stock in the `stock` column
  (e.g. `SA015030S` = 213).
- The CSV `stock` column equals `GET /api/stocks/{id}/supplies` → `amount`: free-for-order stock, already net of
  `claim` (compared on all 141 items with a non-zero claim). Writing `realStock` (§8.7) sets
  `amount = realStock − claim`, so to set free stock exactly, send a relative `amountChange = target − csvStock`.
- Double-shot convention: variant product `SA0xxNNNV` (the variants of one serum share a `pairCode`, 81–84)
  mirrors product set `SA0xxNNNS`; the codes differ only in the trailing letter. 12 pairs exist
  (SA014–SA017 × 005/030/100). There is **no** suffix-less `SA015030`. Rule: `DoubleShotCodeRule` (Domain).
- Other codes ending in `V` exist (`BAL00xxV` gift packages, hand-set stock 1000) — they are **not** double-shots.
- Prod reads the API token from App Setting `Shoptet__ApiToken`; the Key Vault secret `Shoptet--Token` is
  rejected with `invalid-token`.

---

## 9. Design Documents

- **ShoptetApi Adapter F1** (ShoptetPay payout downloads): `docs/superpowers/specs/2026-03-24-shoptet-api-adapter-f1-design.md`
- **ShoptetApi Adapter F1 Implementation Plan**: `docs/superpowers/plans/2026-03-24-shoptet-api-f1.md`
- **Test Environment Hydration Design** (issue #444): `docs/superpowers/specs/2026-03-27-shoptet-test-env-hydration-design.md`
- **Test Environment Hydration Implementation Plan**: `docs/superpowers/plans/2026-03-27-shoptet-test-env-hydration.md`

---

## 10. Invoices API

> **Source:** Shoptet OpenAPI spec at `https://api.docs.shoptet.com/_bundle/Shoptet%20API/openapi.json` — probed 2026-04-15 (issue #548).
> Live API not probed (token not available in this environment); all findings are from the official spec.

### 10.1 Endpoints

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/invoices` | List invoices (paginated, max 1000/page) |
| `GET` | `/api/invoices/{code}` | Get single invoice detail |

### 10.2 Authentication

Same as all other Shoptet API endpoints: `Shoptet-Private-API-Token: <token>` header (see §2).

### 10.3 List Invoices — `GET /api/invoices`

#### Request Parameters

| Parameter | Type | Description |
|---|---|---|
| `isValid` | boolean | Filter by validity flag |
| `proformaInvoiceCode` | string | Filter by linked proforma invoice code |
| `creationTimeFrom` | string (ISO 8601) | Filter by creation date (from) |
| `creationTimeTo` | string (ISO 8601) | Filter by creation date (to) |
| `taxDateFrom` | string (date) | Filter by tax date (from) |
| `orderCode` | string | Filter by linked order code |
| `codeFrom` | string | Filter by invoice code range (from) |
| `codeTo` | string | Filter by invoice code range (to) |
| `varSymbol` | number | Filter by variable symbol |
| `itemsPerPage` | integer | Page size. **Max: 1000** (vs. orders which caps at 50) |
| `page` | integer | Page number (1-based) |

#### Response Envelope

```json
{
  "data": {
    "invoices": [ /* array of invoiceListItem */ ],
    "paginator": { /* see §10.5 */ }
  },
  "errors": [ /* see Errors schema */ ],
  "metadata": { "requestId": "..." }
}
```

> **Key:** The array key is `data.invoices` — NOT `data.items` (unlike some other endpoints).

#### Invoice List Item Fields

| Field | Type | Required | Description |
|---|---|---|---|
| `code` | string | ✓ | Invoice code (e.g. `"2018000004"`) |
| `varSymbol` | `number \| null` | ✓ | Variable symbol — **number type, not string!** |
| `isValid` | boolean | ✓ | Whether invoice is valid |
| `proformaInvoiceCodes` | array | ✓ | Linked proforma invoice codes |
| `orderCode` | `string \| null` | ✓ | Linked order code (can contain letters/dashes) |
| `creationTime` | `datetime \| null` | ✓ | Date of issue (ISO 8601) |
| `billCompany` | `string \| null` | ✓ | Billing company name |
| `billFullName` | `string \| null` | ✓ | Billing full name |
| `price` | object | ✓ | Price summary (see §10.4 for full structure) |
| `changeTime` | `datetime \| null` | — | Date last modified (ISO 8601) |
| `dueDate` | `date \| null` | — | Due date (ISO 8601 date, no time) |
| `taxDate` | `date \| null` | — | Tax date (ISO 8601 date, no time) |

### 10.4 Invoice Detail — `GET /api/invoices/{code}`

#### Path Parameter

| Parameter | Type | Description |
|---|---|---|
| `code` | string | Invoice code (e.g. `2018000004`) |

#### Include Sections (on-demand)

| `include` value | Section |
|---|---|
| `surchargeParameters` | Item surcharge parameters |

#### Response Envelope

```json
{
  "data": {
    "invoice": { /* invoice object */ }
  },
  "errors": [ /* ... */ ],
  "metadata": { "requestId": "..." }
}
```

#### Invoice Object — Top-level Fields

| Field | Type | Required | Description |
|---|---|---|---|
| `code` | string | ✓ | Invoice code |
| `isValid` | boolean | ✓ | Invoice is valid |
| `proformaInvoiceCodes` | array | ✓ | Linked proforma invoice codes |
| `orderCode` | `string \| null` | ✓ | Linked order code |
| `creationTime` | `datetime \| null` | ✓ | Date of issue (ISO 8601) |
| `changeTime` | `datetime \| null` | ✓ | Date last modified (ISO 8601) |
| `dueDate` | `date \| null` | ✓ | Due date |
| `taxDate` | `date \| null` | ✓ | Tax date |
| `varSymbol` | number | ✓ | Variable symbol (numeric) |
| `constSymbol` | `string \| null` | ✓ | Constant symbol |
| `specSymbol` | `number \| null` | ✓ | Specific symbol |
| `weight` | number | ✓ | Unpacked weight in kg (3 decimal places) |
| `completePackageWeight` | number | ✓ | Total package weight in kg (3 decimal places) |
| `billingMethod` | `object \| null` | ✓ | Payment method info (see §10.6) |
| `billingAddress` | object | ✓ | Billing address (see §10.7) |
| `deliveryAddress` | `object \| null` | ✓ | Delivery address (see §10.8) |
| `addressesEqual` | boolean | ✓ | Billing and delivery addresses are the same |
| `price` | object | ✓ | Price summary (see §10.9) |
| `customer` | object | ✓ | Customer info (see §10.10) |
| `eshop` | object | ✓ | E-shop bank details (see §10.11) |
| `items` | array | ✓ | Line items (see §10.12) |
| `documentRemark` | `string \| null` | ✓ | Document remark |
| `vatPayer` | boolean | ✓ | E-shop is a VAT payer |
| `vatMode` | `string \| null` | — | VAT mode (see §10.13) |
| `proofPayments` | array | — | Linked proof payments |

### 10.5 Paginator

```json
{
  "totalCount": 55,
  "page": 1,
  "pageCount": 3,
  "itemsOnPage": 20,
  "itemsPerPage": 20
}
```

### 10.6 Billing Method Object

```json
{ "id": 3, "name": "Cash" }
```

#### Billing Method Code List

| id | Description (EN) | CZ name |
|---|---|---|
| 1 | COD | Dobírka |
| 2 | Wire transfer | Převodem |
| 3 | Cash | Hotově |
| 4 | Card | Kartou |

### 10.7 Billing Address Fields

| Field | Type | Description |
|---|---|---|
| `company` | `string \| null` | Company name |
| `fullName` | `string \| null` | Full name |
| `street` | `string \| null` | Street name |
| `houseNumber` | `string \| null` | House/street number |
| `city` | `string \| null` | City |
| `district` | `string \| null` | County/district |
| `additional` | `string \| null` | Additional address info |
| `zip` | `string \| null` | ZIP/postal code |
| `countryCode` | `string \| null` | 3-character ISO country code (ISO 4217 in spec, but likely ISO 3166-1 alpha-2 in practice, e.g. `"CZ"`) |
| `regionName` | `string \| null` | Region name |
| `regionShortcut` | `string \| null` | Region abbreviation |
| `companyId` | `string \| null` | Company registration number (IČO) |
| `taxId` | `string \| null` | Tax ID (for CZ, same as vatId) |
| `vatId` | `string \| null` | VAT number (e.g. `"CZ289324675"`) |
| `vatIdValidationStatus` | `"unverified" \| "verified" \| "waiting" \| null` | VAT ID verification status |

### 10.8 Delivery Address Fields

Same fields as Billing Address (§10.7) **except** no `companyId`, `taxId`, `vatId`, or `vatIdValidationStatus`.
The delivery address object itself can be `null`.

### 10.9 Invoice Price Object

| Field | Type | Required | Description |
|---|---|---|---|
| `vat` | `string \| null` | ✓ | VAT amount (2 decimal places, e.g. `"42.00"`) |
| `toPay` | `string \| null` | ✓ | Total amount to pay |
| `currencyCode` | string | ✓ | ISO 4217 currency code (e.g. `"CZK"`) |
| `withoutVat` | `string \| null` | ✓ | Price excl. VAT |
| `withVat` | `string \| null` | ✓ | Price incl. VAT |
| `exchangeRate` | number | ✓ | Exchange rate |
| `invoicingExchangeRate` | number | — | Invoicing-specific exchange rate |
| `partialPaymentAmount` | `string \| null` | — | Partial payment value (% or money) |
| `partialPaymentType` | string | — | `"percents"` or `"absolute"` |

> Price fields are returned as **strings with 2 decimal places** (e.g. `"242.00"`), not numbers.

> **`withVat` vs `toPay` for DQT:** Czech invoices can include a "Zaokrouhlení" (rounding) line
> that rounds the total to the nearest full crown. When this occurs, `withVat` holds the
> pre-rounding sum (e.g. `"14321.50"`) and `toPay` holds the post-rounding "Částka k úhradě"
> (e.g. `"14322.00"`). Flexi's `sumCelkem` equals `toPay`. For DQT `TotalWithVat` comparison,
> use `toPay` — the mapper applies it automatically when `|toPay − withVat| < 1 Kč`.
> When they match (no rounding), `withVat == toPay`.

### 10.10 Customer Object

| Field | Type | Description |
|---|---|---|
| `guid` | `string \| null` | Customer GUID |
| `phone` | `string \| null` | Phone number |
| `email` | `string \| null` | Email address |
| `remark` | `string \| null` | Customer remark |

### 10.11 E-shop Object

| Field | Type | Description |
|---|---|---|
| `bankAccount` | `string \| null` | Bank account number (e.g. `"123456789/1234"`) |
| `iban` | `string \| null` | IBAN |
| `bic` | `string \| null` | SWIFT/BIC code |
| `vatPayer` | boolean | E-shop is a VAT payer |

### 10.12 Invoice Item Fields

| Field | Type | Required | Description |
|---|---|---|---|
| `productGuid` | `string \| null` | ✓ | Product GUID |
| `itemId` | integer | ✓ | Item identifier |
| `code` | `string \| null` | ✓ | Variant/product code |
| `itemType` | string | ✓ | Item type (e.g. `"product"`) |
| `name` | `string \| null` | ✓ | Product name |
| `variantName` | `string \| null` | ✓ | Variant name |
| `brand` | `string \| null` | ✓ | Brand/manufacturer |
| `amount` | `string \| null` | ✓ | Quantity (decimal string) |
| `amountUnit` | `string \| null` | ✓ | Unit (e.g. `"ks"`) |
| `remark` | `string \| null` | ✓ | Line remark |
| `priceRatio` | number | ✓ | Discount ratio (e.g. `0.78` = 22% discount; `1.0` = no discount) |
| `weight` | `number \| null` | ✓ | Weight in kg |
| `additionalField` | `string \| null` | ✓ | Additional info |
| `itemPrice` | object | ✓ | Line total price (see §10.12.1) |
| `unitPrice` | object | ✓ | Unit price (see §10.12.1) |
| `purchasePrice` | `object \| null` | ✓ | Purchase price (see §10.12.1) |
| `displayPrices` | array | — | Presentation-form prices (for admin/PDF display) |
| `recyclingFee` | object | — | Recycling fee info |
| `surchargeParameters` | object | — | Surcharge parameters (on-demand via `include`) |
| `consumptionTax` | object | ✓ | Consumption tax details |
| `itemPriceVatBreakdown` | `array \| null` | — | VAT breakdown for non-product items |

#### 10.12.1 Item Price Sub-Object

| Field | Type | Required | Description |
|---|---|---|---|
| `withVat` | `string \| null` | ✓ | Price incl. VAT |
| `withoutVat` | `string \| null` | ✓ | Price excl. VAT |
| `vat` | `string \| null` | ✓ | VAT amount |
| `vatRate` | number | ✓ | VAT rate (%) |

> **Display vs. API items:** For invoices with coupon/volume discounts across multiple VAT rates, the API returns a single discount row while the admin/PDF shows multiple rows (one per VAT rate). Use `displayPrices` array on each item to get the printout representation.

> **Observed on invoice 126000039 (per-line priceRatio discount):** The discount on this invoice is encoded as `priceRatio=0.0000` on the product line (`itemType=product`, `code=TON002030`). `itemPrice.withVat` reflects the discounted total (`0.00`), while `unitPrice.withVat` retains the original unit price (`180.00`). There is NO separate `discount-coupon` or `volume-discount` aggregate row — the discount is applied entirely per-line via `priceRatio`. The shipping (`itemType=shipping`) and billing (`itemType=billing`) rows have `priceRatio=1.0000` and are not discounted. Invoice totals: `price.withVat=158.00`, `price.toPay=158.00`.

#### 10.12.2 Discount handling in Heblo invoice import

Heblo's `ShoptetInvoiceMapper` folds every discount into each product line's
post-discount `PricePerUnit` so the Flexi/Abra mapping (`PricePerUnit = ItemPrice.WithoutVat`)
carries the discount through unchanged. Concretely:

1. Per-line `priceRatio < 1` (including `0.0` = 100% free) → multiply
   `unitPrice.{withVat, withoutVat, vat}` by `priceRatio`.
   Note: Shoptet sends `priceRatio` as a **quoted string** (e.g. `"0.0000"`), not a number.
2. Aggregate rows with `itemType ∈ { discount-coupon, volume-discount, gift }` →
   distribute their `itemPrice.withoutVat` / `itemPrice.withVat` across product lines
   proportionally to each product line's pre-discount `TotalWithoutVat`, then drop the
   aggregate row.

There is no separate discount line in the resulting Flexi invoice. Visibility of the
discount source is preserved only in the original Shoptet invoice and the Heblo import logs.

### 10.13 VAT Modes

| Value |
|---|
| `Normal` |
| `One Stop Shop` |
| `Mini One Stop Shop` |
| `Reverse charge` |
| `Outside the EU` |

(Can also be `null`.)

### 10.14 Notable Differences vs. Orders API

| Aspect | Orders API | Invoices API |
|---|---|---|
| Max `itemsPerPage` | 100 | **1000** |
| List array key | `data.orders` | `data.invoices` |
| `varSymbol` type | string | **number** |
| Price fields type | string (decimal) | string (decimal) |
| Shipping field | Present on order | Not present on invoice |

---

## Product Export Download

**Endpoint:** Shoptet CSV export host (full URL stored in `ProductExportOptions.Url` / `appsettings` — do NOT paste URLs with embedded tokens here).

**Method:** `GET` (with a best-effort `HEAD` probe before the GET to estimate content size).

**Frequency:** Once per day at 02:00 UTC, scheduled by `ProductExportDownloadJob` (Hangfire recurring job).

**Observed behaviour (captured from staging — run the commands below if values are stale):**

To refresh these values from staging, run:
```bash
curl -sS -I --max-time 30 "$PRODUCT_EXPORT_URL"
curl -sS -o /dev/null -w "time_total=%{time_total}s\nhttp_code=%{http_code}\nsize_download=%{size_download}\n" --max-time 600 "$PRODUCT_EXPORT_URL"
echo | openssl s_client -servername "$EXPORT_HOST" -connect "$EXPORT_HOST:443" 2>/dev/null | openssl x509 -noout -dates -subject
```

- HTTP status: Not yet observed from staging — update after first successful run post-deploy.
- `Content-Type`: Not yet observed — expected `text/csv` or `application/octet-stream`.
- `Content-Length`: Not yet observed — HEAD probe result will populate `FileSizeBytes` in telemetry.
- Wall-clock latency for full GET: Not yet observed — check `ElapsedMs` in Application Insights `ProductExportDownload` business event.
- TLS certificate: Not yet observed — run the openssl command above from staging.

**Quirks / gotchas:**
- HEAD support: Unknown until tested. If HEAD returns 405 or times out, the HEAD probe swallows the error and continues with `FileSizeBytes = 0`; this is expected and logged at `Debug` level.
- Token in URL: The export URL likely contains a query-string token (`?token=…` or `?sig=…`). All failure telemetry redacts the query string (replaced with nothing — only the path is logged). Do NOT paste the full URL with token anywhere in this doc.
- Shoptet has no sandbox — the export URL hits the live store. Avoid testing against production outside of normal scheduled windows.

**Resilience configuration:** Per-attempt timeout 120 s, 3 Polly retries with exponential + jitter backoff (base 2 s). Hangfire auto-retry is disabled on this job (`[AutomaticRetry(Attempts = 0)]`); all retry logic lives in Polly only. See `ProductExportOptions` for tunables (`HeadTimeout`, `DownloadTimeout`, `MaxRetryAttempts`, `RetryBaseDelay`).

**Related code:** `ProductExportDownloadJob`, `DownloadFromUrlHandler`, `DownloadResilienceService`, `AzureBlobStorageService.UploadAsync`.

---

## 11. Delivery API

### 11.1 Shipments Endpoint

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/shipments` | List shipments (filter by `orderCode`) |
| `POST` | `/api/shipments` | Create a shipment for an order |
| `GET` | `/api/shipments/order/{code}/shipping-options` | Get available carrier options for an order |

### 11.2 Filtering

Pass `orderCode` as a query parameter to retrieve shipments for a specific order:

```
GET /api/shipments?orderCode={orderCode}
```

Optional `status` filter also available (not used in this integration).

### 11.3 Response Envelope

```json
{
  "data": {
    "items": [
      {
        "guid": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
        "orderCode": "0001234",
        "packages": [
          {
            "name": "Zásilka 1",
            "width": 20,
            "height": 10,
            "depth": 5,
            "weight": 0.5,
            "packagingId": 1,
            "labelUrl": "https://api.myshoptet.com/api/shipments/{guid}/label.pdf",
            "labelZpl": "^XA^FO50,50^ADN,36,20^FDHello ZPL^FS^XZ",
            "trackingNumber": "TRK123456",
            "trackingUrl": "https://carrier.cz/track/TRK123456"
          }
        ]
      }
    ],
    "paginator": {
      "totalCount": 1,
      "itemsPerPage": 10,
      "currentPage": 1,
      "pageCount": 1
    }
  },
  "errors": []
}
```

### 11.4 Error Envelope

When Shoptet returns an error (non-2xx or populated `errors[]`):

```json
{
  "data": null,
  "errors": [
    {
      "errorCode": "shipment-not-found",
      "message": "Shipment not found for given order",
      "instance": "/api/shipments?orderCode=0001234"
    }
  ]
}
```

### 11.5 Labels

- `labelUrl` — PDF download URL, may be `null` if the label has not been generated yet.
- `labelZpl` — Raw Zebra ZPL string for direct USB printing, may be `null`.
- An order may have multiple shipments, each with multiple packages. All are returned; the kiosk prints each.
- If both `labelUrl` and `labelZpl` are `null` for all packages, labels have not been generated yet.
- **Generation latency is significant — confirmed minutes, not seconds (live, 2026-06-09).** A `POST /api/shipments` returns a shipment in `requested` state with `labelUrl: null` and `trackingNumber: null`; both populate (status → `created`) only once Balikobot/the carrier finalizes. For order 126000035 ("PPL na výdejní místo") this took **several minutes**. Implication: the `GetPackageLabelPdf` readiness poll (5×1s) will almost always 404 if a print is attempted immediately after scanning — the label must be re-fetched/reprinted once ready (from Zásilky), or the print retried.

### 11.5.1 Package `name` is NOT a stable match key — and shipments accumulate per order

> **Verified 2026-06-10 against the live test store (780175), order `126000035`.** A GET returned **12 shipments** for the single order.

Hard-won findings from the FillTrackingNumbers backfill job — read before matching packages to DB rows:

- **`packages[].name` is non-unique within an order.** Every package across all 12 shipments was named `"Vlastní balení"` ("custom packaging" — the packaging type, not an identifier). Building a `Dictionary` keyed by `name` will throw a duplicate-key exception the moment two non-dead packages share a name.
- **`packages[].name` is NOT stable across label generation.** Immediately after `POST /api/shipments` (status `requested`, label not yet ready) the package name is a placeholder sequence (`"1"`, `"2"`, …). Once the carrier label generates, Shoptet **renames** the package to the packaging type (`"Vlastní balení"`). So a name persisted at scan time will not match the name read back later. **Never match a persisted package to a live label by name.**
- **Shipments accumulate; `ResetOrderShipmentHandler` orphans the DB `ShipmentGuid`.** Each pack/reset cancels the old shipment (status → `canceled`/`deleted`) and creates a brand-new one. The Heblo `Package` row is **not** updated on reset, so its `ShipmentGuid` points at a now-cancelled shipment that still carries an (invalid) tracking number. The live, deliverable tracking number lives on a different, newer shipment.
- **Latest active shipment = the last non-dead shipment in the response.** Shoptet returns shipments **oldest-first** (the `guid` is UUIDv7, time-ordered). "Active" = status not in `{canceled, cancel_requested, deleted, request_failed}`. To resolve the current tracking number for an order, take the **last** active shipment and read its package tracking number — ignore the persisted `ShipmentGuid` and all package names. Implemented as `IShipmentClient.GetLatestActiveTrackingNumberAsync` and used by `FillTrackingNumbersJob`.
- Each Heblo-created shipment has **exactly one package** (`ScanPackingOrderHandler`/`ResetOrderShipmentHandler` always send a single `packages[]` entry), so an order's single tracking number maps to its single `Package` row.

### 11.6 Authentication

Same host (`https://api.myshoptet.com`) and `Shoptet-Private-API-Token` header as all other Shoptet endpoints. `ShoptetApiSettings.BaseUrl` and `ShoptetApiSettings.ApiToken` are reused — no new configuration keys.

### 11.7 Implementation status

- **Backend** (`POST /api/shipment-labels`) — complete. Fetches labels by order code, returns PDF URL + ZPL string per package, maps 29XX error codes for not-found and not-generated cases.
- **UI / Balení module** — not yet implemented. The Balení kiosk PWA needs a new screen that calls this endpoint and sends the ZPL payload to the USB-connected Zebra printer. The cloud backend is data-only — USB hardware access happens entirely on the kiosk device.

---

### 11.8 GET /api/shipments/order/{code}/shipping-options

> **Probed 2026-05-19** against the production API token (store 780175 / anela.cz staging, orders 126000032–126000035).

Returns the available carrier options for a specific order. Must be called before `POST /api/shipments` to obtain the `shippingId` required by the create endpoint.

#### Path parameter

| Parameter | Type | Description |
|---|---|---|
| `code` | string | Shoptet order code (e.g. `126000035`) |

#### Response shape (200)

```json
{
  "data": {
    "shippingOptions": [
      {
        "shippingId": 236806,
        "methodName": "PPL (do ruky)",
        "carrierCode": "ppl-cz",
        "serviceCode": "ppl-cz-private-address",
        "maxShipment": 1,
        "carrierAddresses": [],
        "bankAccounts": [],
        "branch": "balikobot"
      }
    ]
  },
  "errors": null,
  "metadata": {
    "requestId": "..."
  }
}
```

#### Field semantics

| Field | Type | Description |
|---|---|---|
| `shippingId` | integer | Carrier-specific shipment identifier — pass as `shippingId` in `POST /api/shipments`. **Per-order value**, different for each order even for the same shipping method. |
| `methodName` | string | Human-readable shipping method name |
| `carrierCode` | string | Carrier code (e.g. `ppl-cz`, `zasilkovna`) |
| `serviceCode` | string | Carrier service code (e.g. `ppl-cz-private-address`) |
| `maxShipment` | integer | Maximum number of shipments allowed for this order |
| `carrierAddresses` | array | Pickup point / branch addresses (empty for home delivery) |
| `bankAccounts` | array | Carrier bank accounts (required for COD — empty when not applicable) |
| `branch` | string | Integration branch identifier (e.g. `balikobot`) |

#### Observed behaviour

- Returns an empty `shippingOptions: []` when the order's shipping method has no Balikobot carrier integration configured (e.g. GLS, Zásilkovna on this store), or when Balikobot is not set up in the store at all.
- The `shippingId` value is **unique per order** (observed: different integer per test-seed order 126000032–126000035, all PPL do ruky). Do not cache or reuse across orders.
- The `shippingId` is **not** the same as the numeric shipping method ID used in the expedition list URL filter (`?f[shippingId]=6`).

---

### 11.9 POST /api/shipments — Create Shipment

> **Probed 2026-05-19** against the production API token. Schema fully confirmed from OpenAPI spec + 422-error iteration. Successful creation was blocked by the test store having no Balikobot carrier configured (`GET /api/shipments/carriers` returns `[]`) — the request body shape was confirmed up to the carrier-integration boundary (`errorCode: invalid-request-data`, `instance: integration-call`).

Creates a shipment for an order. Triggers Balikobot carrier API call synchronously.

#### Request body

```json
{
  "data": {
    "orderCode": "126000035",
    "shippingId": 236806,
    "note": null,
    "cod": null,
    "addressId": null,
    "bankAccountId": null,
    "packages": [
      {
        "width": 30,
        "height": 20,
        "depth": 15,
        "weight": "0.500"
      }
    ]
  }
}
```

**Required fields:**

| Field | Type | Required | Description |
|---|---|---|---|
| `data` | object | yes | Envelope wrapping all fields (Shoptet standard pattern) |
| `data.orderCode` | string | yes | Shoptet order code |
| `data.shippingId` | integer\|null | yes (if Balikobot) | From `GET /api/shipments/order/{code}/shipping-options` — the `shippingId` field |
| `data.packages` | array | yes (min 1 item) | Package dimensions and weight |

**Optional fields:**

| Field | Type | Description |
|---|---|---|
| `data.note` | string\|null | Shipment note |
| `data.cod` | string\|null | COD override — `null` = use order COD; `"0.00"` = no COD; any other value overrides amount |
| `data.addressId` | integer\|null | From `carrierAddresses[].id` in shipping-options (for pickup points) |
| `data.bankAccountId` | integer\|null | From `bankAccounts[].id` in shipping-options — required when `cod` is sent |

**Package object — three mutually exclusive variants (oneOf):**

*Variant A: by dimensions*
```json
{ "width": 30, "height": 20, "depth": 15, "weight": "0.500" }
```

*Variant B: by packaging type + weight*
```json
{ "packaging": 6, "weight": "0.500" }
```

*Variant C: by orderPackagingId (pre-configured packaging)*
```json
{ "orderPackagingId": 3 }
```

**Weight unit: kilograms (kg).** The `weight` field accepts `string | null | integer`. String format is decimal kg (e.g. `"0.500"`, `"1.00"`). The `typeWeight` schema in the OpenAPI spec confirms: *"weight in kg, unpacked. 3 decimal places."* The GET response `shipmentPackage.weight` examples show `1` (numeric, kg).

**Dimensions** (`width`, `height`, `depth`) are integers in **centimetres**. The OpenAPI spec examples (`10`, `20`, `30`) originally led us to assume millimetres, but a live order confirmed centimetres: sending `300/200/150` made Shoptet display a `3 m × 2 m × 1.5 m` package (i.e. it read the values as cm). We now send `30/20/15` for the default `0.3 × 0.2 × 0.15 m` box. _(Finding confirmed 2026-07-03.)_

#### Response shape (201 Created)

```json
{
  "data": {
    "guid": "1e3f3f32-3f3f-6766-3f3f-02423f1f0004",
    "checkUrls": null
  },
  "errors": null
}
```

| Field | Type | Description |
|---|---|---|
| `data.guid` | string (UUID) | Shipment GUID — use with `GET /api/shipments?orderCode=...` to poll for label readiness |
| `data.checkUrls` | array\|null | URL(s) to poll for async completion — `null` by default; only available if explicitly enabled by Shoptet |

#### Error codes (422)

| errorCode | instance | Meaning |
|---|---|---|
| `invalid-request-data` | `data` | Outer `data` wrapper missing |
| `invalid-request-data` | `data.packages[0]` | Package object doesn't match any variant (oneOf mismatch — check required fields) |
| `invalid-request-data` | `data.packages[0].weight` | Double (float) value sent; weight must be string, null, or integer |
| `invalid-request-data` | `data.packages[0].orderPackagingId` | Required when using variant C |
| `invalid-request-data` | `data.packages[0].packaging` | Must be integer (not a nested object) |
| `invalid-request-data` | `integration-call` | **Carrier (Balikobot) rejected the request.** Shoptet wraps the carrier error with this generic message. Causes include: carrier not configured, invalid address, address validation failure, or missing carrier account. |
| `shipment-validation-failed` | `data.orderCode` | Invalid recipient address (missing phone/email/fullName/street/city/zip), invalid currency, invalid country |
| `shipment-validation-failed` | `data.bankAccountId` | Required when COD is sent |
| `shipment-validation-failed` | `data.cod` | COD exceeds carrier maximum (100 000.00) |

#### Label readiness latency

After a successful `201` response, the shipment is in `requested` status. The label is not immediately available.

**Confirmed workflow:**
1. `POST /api/shipments` → `201` with `guid`
2. Poll `GET /api/shipments?orderCode={code}` — check `items[].packages[].labelUrl != null`
3. When `labelUrl` is non-null, the label is ready for download

**Status lifecycle** (from OpenAPI spec code list):

| Status | Meaning |
|---|---|
| `requested` | Shipment submitted to carrier, label not yet ready |
| `request_failed` | Carrier rejected the request |
| `created` | Label ready (tracking number assigned) |
| `in_transit` | Parcel picked up by carrier |
| `ready_for_pickup` | Available at pickup point |
| `delivered` | Delivered |
| `failed` | Delivery failed |
| `back_transit` | Return in transit |
| `returned` | Returned to sender |
| `cancel_requested` | Cancellation requested |
| `canceled` | Canceled |
| `closed` | Closed |
| `deleted` | Deleted |

**Anela consumption:** `CompleteDeliveredOrdersJob` polls orders in states 70/82 hourly and, when any of their shipments reports `delivered`, moves the order to `-3` ("vyřízena"). With the `is-delivered-order-completion-test-source-enabled` feature flag on, it polls test state 73 ("Oprava-robot") instead — a controlled pool for end-to-end testing.

**Webhook alternative:** `shipment:create` webhook fires when carrier confirms the shipment (tracking number assigned, label ready). Register via Shoptet webhooks if polling is undesirable.

**Observed latency:** The test store has no Balikobot configured so label-ready latency was not directly measured. For the PPL carrier via Balikobot the expected flow is synchronous within the carrier call — label should be available within a few seconds of the `POST` completing. The `checkUrls` field (when non-null) provides a polling URL for async carriers.

#### Multi-package carrier constraints (confirmed live 2026-06-10)

**PPL "výdejní místo" (parcel box) does not support multi-package shipments.** Sending `packages: [{...}, {...}]` (2 items) succeeds with HTTP 201, but Balikobot/PPL silently creates only **1 package** — the returned label shows `1/1` and `GET /api/shipments?orderCode=...` returns a single package entry. No error is returned.

Implication: if the operator selects "Více balíků" for a PPL parcel-box order, the backend produces N=2 `ScanShipmentPackage` entries (second one with `LabelUrl = null`), `pendingCompletion = true`, and the `PackingLabelPrintModal` opens for a 2-label sequence. Label 1 prints successfully after backoff. Label 2 never gets a URL — `printLabelWithReadiness` times out (30 s), operator sees the timeout screen, must cancel. Order stays unpacked.

**Workaround (operator):** Do not use "Více balíků" for PPL výdejní místo. Use the standard single-scan flow.

**Follow-up required:** Add a check after `CreateShipmentAsync` — compare the actual package count returned by `GET /api/shipments?orderCode=...` against the requested `n`. If fewer packages were created, surface a warning to the operator (e.g. "Dopravce vytvořil pouze X/N balíků").

#### Test store limitation

The staging store (780175 / `api.myshoptet.com` with token `Shoptet:ApiToken`) has **no Balikobot carriers configured** (`GET /api/shipments/carriers` returns `[]`). All `POST /api/shipments` calls in the test store will return `errorCode: invalid-request-data, instance: integration-call`. Integration tests for shipment creation must run against the production store or a store with Balikobot configured.

---

### 11.10 POST /api/shipments/{guid}/cancel-request — Cancel Shipment

> **Probed 2026-05-21** against the official OpenAPI spec (`https://api.docs.shoptet.com/_bundle/Shoptet%20API/openapi.json`).

Requests cancellation of an existing shipment. Forwarded to the carrier asynchronously — the API accepts the request immediately and the carrier processes the actual cancellation in the background.

> **⚠️ Common mistake — there is NO `DELETE /api/shipments/{guid}` endpoint.** Calling `DELETE` returns `404` / `405`. The only documented cancellation mechanism is this `POST .../cancel-request`. Anela hit this bug prior to 2026-05-21 in `ShoptetShipmentClient.DeleteShipmentAsync` — `ResetOrderShipmentHandler` consistently failed with `ShipmentDeleteFailed` because the underlying DELETE never succeeded.

#### Path parameter

| Parameter | Type | Description |
|---|---|---|
| `guid` | string (UUID) | Shipment GUID returned by `POST /api/shipments` |

#### Request body

**None.** No body, no query params.

#### Response (202 Accepted)

Empty body. Cancellation has been accepted for forwarding to the carrier — it is NOT yet final.

#### Error codes

| HTTP | errorCode | instance | Meaning |
|---|---|---|---|
| 404 | `shipment-not-found` | `payload` | Shipment GUID does not exist (already removed / never created). Treat as idempotent success. |
| 422 | `invalid-request-data` | `integration-call` | Carrier rejected the cancellation request (e.g. shipment already in transit). |

#### Final-state semantics

`202` does NOT mean the shipment is cancelled — only that the request was accepted. Poll `GET /api/shipments/{guid}` to observe the actual lifecycle:

```
requested → cancel_requested → canceled → deleted
created   → cancel_requested → canceled
in_transit → (cancellation may be rejected by carrier with 422)
```

#### Anela usage pattern (Balení reset flow)

`ResetOrderShipmentHandler` fires `POST .../cancel-request` and **immediately** calls `POST /api/shipments` to create a replacement — it does **not** poll for the cancel to complete. Trade-off:

- Operator experience is fast (single confirm-then-print cycle on the kiosk).
- The old shipment may briefly co-exist with the new one in `requested` state at the carrier.
- A `404` from cancel-request is treated as success — the shipment is already gone, no further action needed.

`ShoptetShipmentClient.CancelShipmentAsync` returns silently on `404` and throws `HttpRequestException` on any other non-2xx status.

---

## Multi-package shipments (`POST /api/shipments`)

The packaging scan can request **N parcels** for one order. We send the `data.packages`
array with N entries (same width/height/depth; weight = order weight ÷ N, floored at
`MinPackageWeightGrams`). Shoptet returns one shipment GUID with N distinct package names;
`GET /api/shipments?orderCode={code}` then lists all N packages, each with its own label
URL / tracking number once ready.

**To verify on staging before relying on it:** create a multi-package shipment for a test
order, confirm Shoptet returns N distinct package names and N printable labels, and that the
order can still be marked packed (status 52) afterwards.

## Price lists API

Base: `https://api.myshoptet.com`, header `Shoptet-Private-API-Token`.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/pricelists` | All price lists configured on the e-shop. Identifies the default one. |
| GET | `/api/pricelists/{id}` | All items of one price list, synchronous. Paginated: `itemsPerPage` default and **max 100**, `page` from 1. |
| PATCH | `/api/pricelists/{id}` | Update prices of individual items. |
| PATCH | `/api/pricelists/{id}/batch` | Async bulk update, JSONL body, max 100 MB. **Not used — see below.** |

**`GET /api/pricelists/{id}/snapshot` is deliberately not used for the bulk read.** Like
`GET /api/products/snapshot` (§4.3), snapshot endpoints require a registered `job:finished`
webhook and return unusable results without webhook infrastructure. The synchronous
`GET /api/pricelists/{id}` returns the same `data.pricelist[]` / `data.paginator` shape and
needs no webhook, so Heblo reads through it instead.

### GET response shape — VERIFIED LIVE 2026-09-04

**`GET /api/pricelists` returns NO `default` flag.** Each entry is only `{id, name}`. Any
code branching on a `default` property silently finds nothing. The retail list must be
configured explicitly. On the Anela store:

| id | name | role |
|---|---|---|
| 1 | Hlavní ceník | **retail / source of truth** |
| 32 | Bezobal | |
| 38 | Velkoobchodní ceník | wholesale |
| 39 | Velkoobchodní 35% | wholesale |

**`GET /api/pricelists/{id}` item shape — there is NO `priceWithVat` field on read.**
The price is nested, and its VAT meaning comes from sibling fields:

```json
{
  "code": "MAS001180",
  "currencyCode": "CZK",
  "includingVat": true,
  "vatRate": "21.00",
  "price": { "price": "390.00", "commonPrice": null, "buyPrice": "199.18",
             "priceRatio": "1.000", "actionPrice": null },
  "sales": { ... },
  "orderableAmount": { "minimumAmount": null, "maximumAmount": null },
  "prices": { "purchasePrice": { "price": null, "vatRate": "21.00", "includingVat": true } }
}
```

- `price.price` is a **string or null**; `null` means no price set in that list.
- `includingVat` is a real boolean. On this store it is `true` — **Shoptet retail prices are
  stored INCLUDING VAT.** Never assume; read the flag per item.
- `vatRate` is a string percentage (`"21.00"`).
- The read field names differ from the PATCH field names (below). Reading `priceWithVat`
  yields null for every item.
- `price.commonPrice` is the struck-through "regular" comparison price the shop displays
  (e.g. MAS2-008050: `price` 217.00, `commonPrice` 310.00). It is **not** the selling price —
  the customer pays `price.price`.

**Action price ("akční cena") — verified live 2026-10-01.** `price.actionPrice` is `null` or
an object:

```json
"actionPrice": { "price": "490.00", "fromDate": null, "toDate": null }          // BAL0001M
"actionPrice": { "price": "620.00", "fromDate": "2025-11-18", "toDate": "2025-12-23" } // BAL0007M
```

- `price` has the same string format and `includingVat` meaning as `price.price`.
- `fromDate` / `toDate` are `yyyy-MM-dd` or `null`; `null` means that bound is open.
- **Expired actions stay in the list.** ~40 BAL* sets still carry 2025-11-18..2025-12-23
  actions; the shop ignores them. An action with both dates `null` (BAL0001M) **is** running —
  the shop sells at 490, not 539. Checked against the live shop: every visible product shows
  `price.price` except BAL0001M, which shows its open-ended action price.
- Some stale actions are *above* the regular price (BAL0003M: 570 vs 619). Irrelevant while
  they are expired; the rule below does not special-case them.

**Effective selling price rule** (`ProductPriceEshop.FromPriceList`): the action price applies
when `actionPrice.price > 0`, `fromDate` is null or ≤ today, and `toDate` is null or ≥ today;
otherwise `price.price` applies. "Today" is the Europe/Prague date. **Both bounds are treated
as inclusive days** — an assumption: Shoptet does not document whether the action still runs on
`toDate`. An action whose price or dates cannot be parsed is dropped (logged as a warning) so a
garbled window never becomes an open-ended discount.

Who uses which price:
- **Catalog** (`ShoptetEshopPriceClient` → `ProductPriceEshop.PriceWithVat/PriceWithoutVat`) uses
  the **effective** price — margins M0–M3, analytics, picking lists and MCP tools see what the
  customer actually pays. `RegularPriceWithVat`, `ActionPriceWithVat`, `ActionFrom`,
  `ActionUntil`, `IsInAction` carry the rest. Evaluated when the snapshot is taken (every 30
  min), so an action boundary at midnight is picked up within one refresh.
- **Heblo-as-master price sync** (`GetPricesWithVatAsync`, `PriceComparisonService`) compares
  the **regular** `price.price` only — an action is not drift against the master price.

**Filtering:** `?code=MAS001180` (singular) works and returns `totalCount: 1`. `codes=` is
rejected: `{"errorCode":"invalid-parameter","message":"Unsupported query parameters found: codes"}`.

**Single-product read for the price write-through path.** `GET /api/pricelists/{id}?code=X`
is also how `ShoptetPriceListClient.GetPriceWithVatAsync` fetches one product's current price
as the pre-write read before `SetProductPriceHandler` (see `docs/features/product-pricing.md`)
pushes a new price to Shoptet — reading the current price to log as `OldPriceWithVat` without
paging through the whole price list. The write path depends on this `code=` singular filter
behaving as documented above; if Shoptet ever changed it to reject or ignore the parameter, the
pre-flight read (and therefore every price write) would break.

**Paginator** carries `totalCount`, `page`, `pageCount`, `itemsOnPage`, `itemsPerPage`.

**Item price fields on PATCH — `price`, `priceWithVat` and `priceWithoutVat` are OBJECTS,
not scalars.** _(Corrected 2026-09-10 after a live 422; the earlier table listed them as flat
fields.)_ Each is a sibling **group** with the same members as the read-side `price` object:
`price`, `commonPrice`, `buyPrice`, `priceRatio`, `actionPrice`. Sending the amount flat
returns 422:

```json
{"errors":[{"errorCode":"invalid-request-data",
            "message":"String value found, but an object is required",
            "instance":"data[0].priceWithVat"}]}
```

Correct body — only the members you send are changed:

```json
{"data":[{"code":"DEO007005","priceWithVat":{"price":"390.00"}}]}
```

| Group / field | Meaning |
|---|---|
| `price.*` | Sets the stored price directly, no recalculation. Interpretation depends on the list's `includingVat`. |
| `priceWithVat.*` | Sets the price including VAT; Shoptet recalculates the stored form. |
| `priceWithoutVat.*` | Sets the price excluding VAT; Shoptet recalculates. |
| `*.buyPrice` | **Writable only on the default price list**; stays `null` on all others. |
| `vatRate`, `includingVat` | Flat item-level fields (not in a group). Optional; changing either triggers recalculation. |

Schema constraints (from the [OpenAPI spec](https://api.docs.shoptet.com/_bundle/Shoptet%20API/openapi.json)):
`additionalProperties: false` on the item and on every group — an unknown key is a 422, not
an ignored field. Each item needs `code` plus at least one more property (`minProperties: 2`).
Every amount is a **string with exactly 2 decimals** (`^(-)?[0-9]+\.[0-9]{2}$`); `vatRate`
matches `^[0-9]+\.[0-9]{2}$` and `priceRatio` takes 4 decimals.

**Zero vs null (rollout from 2026-09-14, feature-flagged per e-shop).** A literal `0`
in `data.price.price`, `data.price.commonPrice`, `data.price.buyPrice` or
`data.prices.purchasePrice.price` used to *clear* the price. After the flag flips, `0`
means a genuine zero price and only `null` clears it. Never send `0` to mean "no price" —
omit the product instead. CSV/XML import/export gained the same empty-cell vs `0`
distinction.

**Async endpoints require a webhook.** Every async endpoint — including
`PATCH /api/pricelists/{id}/batch` — returns **403 and never queues the job** unless the
`job:finished` webhook is registered for the e-shop. The response is `202` with a `jobId`;
the result is then read from `GET /api/system/jobs/{jobId}`, whose `log` attribute
identifies rows by their 1-based position in the uploaded file. A failed job is marked
failed 3 hours after creation and emits **no** `job:finished` webhook.

**Why Heblo uses per-item PATCH, not batch:** the price sync pushes only *changed*
prices — a handful per run — so the batch endpoint's inbound-webhook dependency buys
nothing. Batch remains the option if a bulk repricing is ever needed.

## Product images API (verified 2026-11-01 on production)

Used for the 2026-11-02 label photo swap (64 products). Gallery path segment is `shop`.

| Method | Path | Notes |
|---|---|---|
| `GET` | `/api/products/{guid}?include=images` | `images[]`: `name` (e.g. `66-7.jpg`), `priority`, `description`, `seoName`, `isMainImage`; `variants[].image` = image `name` |
| `POST` | `/api/products/{guid}/images/shop` | **Async**, body `{"data":{"images":[{"sourceUrl","priority","description"}]}}`. Upload is by **public URL** only (SAS link works); max 100 per call. Returns `202 {data:{jobId}}`; poll `GET /api/system/jobs/{jobId}` until `status` is `completed`. New images get new names (`66.jpg`, `66-1.jpg`, …) |
| `PATCH` | `/api/products/{guid}/images/shop` | Sync. `{"data":{"images":[{"name","priority"}]}}`. The image with `priority` 1 becomes `isMainImage` |
| `PATCH` | `/api/products/{guid}` | `{"data":{"variants":[{"code","image":"<image name>"}]}}` re-points a variant's photo; the image must already exist on the product. Send only `code` + `image` |
| `DELETE` | `/api/products/{guid}/images/shop/{name}` | `409` if a variant still uses the image (unless `removeReference=true`, which clears the variant's photo — do not use) |
| `PATCH` | `/api/products/{guid}/images/shop/source` | Async; replaces an image's file in place keeping its name (not used) |

**Requires a registered `job:finished` webhook.** Without one, `POST …/images/shop` returns `403 required-webhook-registration` and nothing is queued (same restriction as §3.11 and the async note in the price-list section). The webhook only has to *exist*; the job result can be read by polling. For the swap a placeholder `POST /api/webhooks` registration (`event: job:finished`, any URL) was used and deleted afterwards (`DELETE /api/webhooks/{id}`).

**Variant photos follow the main image.** When a product's main image changes, Shoptet itself moves variants that used the *old* main image onto the *new* main image, even if the request never touched them. If such variants must keep their old photo, PATCH them back before deleting the old image.

**Original files** (for backups) are served unsigned at `https://cdn.myshoptet.com/usr/<domain>/user/shop/orig/<seoName>`; the `cdnName` values are resized (1024 px) copies.

**Safe per-product order:** upload new → set priorities (new main = 1) → re-point variants → verify → delete old images. A rollback script restores `priority` and variant `image` values from a backup manifest.

### Product visibility (verified 2026-11-01 on production, read; write documented before first use)

- `GET /api/products` (list) and `GET /api/products/{guid}` both return `visibility`. Values seen on the live store: `visible`, `hidden`. The list response has no variant `code`; codes only come from the product detail (`variants[].code`).
- Write: `PATCH /api/products/{guid}` with body `{"data":{"visibility":"visible"|"hidden"}}` (same endpoint the variant `image` re-point uses; send only the field you change). Re-read the product afterwards to confirm.
- Double-shot sets are two products per size family: the **V** product (customer-facing, variants `SAxxx005V/030V/100V`) and one **S** product per size (`SAxxx005S`, `…030S`, `…100S`, composition / price and stock sync, must stay hidden).
