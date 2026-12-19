# Handoff: Smartsupp UX — 3/3 Visitor context (what they browse, what they want)

Brainstorm held 2026-10-16 between Ondrej and Claude. Sibling handoffs:
[1/3 Composer](smartsupp-ux-1-composer.md) · [2/3 Contact history](smartsupp-ux-2-history.md).
The operator's feedback and the overall goal are quoted in full in 1/3, §1.

**Nothing is designed in detail or built yet.** Continue the `superpowers:brainstorming` flow on the
**architectural path**, starting at "Propose 2-3 approaches", after the spike in §4.

## 1. The complaint

> ve smartupp … vidím co si prohlížela, o co se zajímá. To v heble taky nevidím.

**Goal:** the operator sees what the visitor browsed before and during the chat, and what they
seem to be interested in. Ideally Heblo does this **better** than Smartsupp, because it can turn
a URL into a product with name, photo, price, stock and the customer's order history.

## 2. Key finding: our docs say browsing history is impossible, and that is wrong

- `docs/integrations/smartsupp-visitor-api.md` (spiked 2026-05-20) concluded "browsing history
  is not available over REST". It based that on `GET /v2/visitors/{id}/pages` returning
  `400 not_implemented`.
- The live OpenAPI spec (`https://api.smartsupp.com/v2/specs/open-api.json`, read 2026-10-16) has
  **`GET /visitors/{id}/paths`** (scope `visitors:read`, which our token already has since
  `GET /visitors/{id}` works):

```jsonc
// 200
[ { "url": "https://www.anela.cz/…", "title": "Page title", "created_at": "2026-10-16T09:12:00Z" } ]
// 404 { "code": "not_found", "message": "Visitor not found" }
```

The earlier spike tried the wrong path name. **Correct `smartsupp-visitor-api.md` once the spike
in §4 confirms it.**

## 3. Current state (verified 2026-10-16)

**Backend**
- `UseCases/GetVisitorInfo/GetVisitorInfoHandler.cs`:
  - calls `GET visitors/{id}` and caches OS, browser and visit count on the conversation row for
    24 h (`VisitorInfoFetchedAt`)
  - its "pages" list (`BuildPageHistory`, around L80) is **only the distinct `PageUrl` values of
    this conversation's messages**, i.e. pages where the visitor typed something, not their
    browsing
- `UseCases/GetContactShoptetInfo/GetSmartsuppContactShoptetInfoHandler.cs`:
  - reads `shoptet_user_guid` / `shoptet_guid` / `shoptet_cart_updated_at` from the conversation
    `Variables` (set by the Shoptet–Smartsupp integration on the e-shop)
  - resolves the Shoptet customer and recent orders
- The visitor fields `page_url` / `page_title` (current page) and `is_online` are available
  from `GET /visitors/{id}` but aren't mapped into the DTO today.

**Frontend**: `frontend/src/components/customer-support/smartsupp/`
- `VisitorInfoCard.tsx` (73 lines): OS, browser, and the page URLs as raw links.
- `ShoptetCustomerCard.tsx` (100 lines): customer, group, price list, address, recent orders with
  an admin link, and when the cart was last updated.
- Both sit in `ContactDetailsPanel`, which is **collapsed by default**. See 2/3 §2: the operator
  may never have seen this context at all.
- Polling: visitor info `staleTime` is 10 min (`api/hooks/useSmartsupp.ts:99`), Shoptet info is
  5 min (L81).

## 4. Spike to run first (throwaway; no sandbox, so read-only calls only)

For 3–5 real visitor IDs (one online now, one recently offline, one weeks old):
1. Call `GET /visitors/{id}/paths`. Record:
   - how far back it reaches (this visit only, or previous visits too?)
   - ordering and maximum length
   - whether `title` is filled
   - whether it works for offline visitors
2. Call `GET /visitors/{id}` while the visitor is online. Check whether `page_url`/`page_title`
   give a live "currently on" value.
3. Look at what a product URL on anela.cz looks like in the paths (slug, query params, UTM).
   Then check whether Heblo's catalogue can match it. Shoptet product URL or slug → product code.
   Look at what the Shoptet/catalog adapters already expose (e.g. `shoptet_raw` mirror, product
   `url` field).
4. Write the findings to `docs/integrations/smartsupp-visitor-api.md` (replacing the wrong
   "not available" conclusion) **before** building on them.

## 5. Suggested scope (to be confirmed in design)

**A. Real browsing history (core)**
- Replace `BuildPageHistory` with data from `/visitors/{id}/paths`. Keep message `PageUrl` as a
  fallback when the call fails or returns 404.
- Display: a compact timeline grouped by visit, with page title rather than raw URL, relative
  time, and the current page highlighted with an "právě tady" marker when the visitor is online.
- Caching:
  - paths change while the chat is open, so use a short TTL for open conversations (e.g. 1–2 min,
    matched to FE polling)
  - **snapshot at conversation close** so history stays readable after Smartsupp's own retention
    expires
  - decide in design whether to store the paths (new table or JSON column, which means a
    migration that auto-applies at startup) or keep them cache-only

**B. Interest summary (Heblo-only advantage)**
- Classify paths: product pages → resolve to catalogue products (name, image, e-shop price,
  stock); category pages; cart/checkout steps; blog/FAQ.
- Show "Zajímá se o:" with up to N product chips, most recent or most viewed first. Each chip
  shows availability, which is exactly what the operator needs to answer "máte skladem…?".
- Checkout signals: "byl v košíku 10:42" (`shoptet_cart_updated_at` already exists) and "prošel
  do pokladny".
- Cart *contents* are not available from what we know today. Treat that as out of scope unless
  the spike or the Shoptet API docs show a way (document any Shoptet finding in
  `docs/integrations/shoptet-api.md` first, per CLAUDE.md).

**C. Visibility**
- Context is useless if the panel is closed. Coordinate with 2/3 §4: open the panel by default,
  or surface a one-line context strip in the conversation header ("Na stránce: Pleťové sérum X ·
  3. návštěva · zákazník, 4 objednávky").

**D. Optional follow-ups (not in scope; list them in the spec)**
- Feed the interest summary into the AI draft-reply prompt ("customer viewed product X").
- Product-card reply (`cards` attachment, see 1/3 §4) from a chip: "poslat produkt".

## 6. Constraints and gotchas

- Rate limits: the client retries on 429. Don't call `/paths` from list views, only for the open
  conversation.
- Privacy: browsing data is personal data. Show it to support roles only, behind the existing
  Smartsupp permission. Don't log full URL lists at Information level.
- Stock: use **`WarehouseStock`**, not `StockData.Available`, which includes sklad výroby (see
  memory "Available counts sklad výroby"). E-shop price: the catalog reads REST
  `/api/pricelists`, and an action price can linger after expiry.
- Process docs: `GetVisitorInfo/**`, `GetContactShoptetInfo/**`, `SmartsuppController.cs` and
  the Smartsupp adapter are owned by `docs/processes/flow-smartsupp-reply.md`
  (`module-smartsupp.md` has `owns: []`). Also update `sync-smartsupp-webhooks.md` when
  `SmartsuppApiClient` (co-owned adapter) or `Persistence/Smartsupp` changes, e.g. a `/paths`
  method or a snapshot column. Update them in the same PR and run `python3 scripts/process-docs/check.py index`.
- DTOs are classes; regenerate the TS client (`dotnet msbuild -t:GenerateFrontendClientManual`).

## 7. Success criteria

- For a visitor currently on anela.cz, the operator sees the page they're on and the pages they
  visited before opening the chat, as titles rather than URLs.
- Product pages appear as product chips with availability, without the operator opening the
  e-shop or Smartsupp.
- After the chat closes, the browsing snapshot is still visible in history (2/3).
- The operator says they no longer open Smartsupp to see "co si prohlížela".
