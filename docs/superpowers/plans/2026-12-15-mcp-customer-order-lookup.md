# MCP customer order lookup (Customer Care) — implementation plan

**Goal:** Give the Customer Care agent read-only order lookup over Heblo MCP so she can answer
"where is my order?", delivery, payment and return questions. Paperclip task ANE-13.

**Architecture:** A new vertical slice `Application/Features/CustomerOrders` with two MediatR
use cases (`FindCustomerOrders` and `GetCustomerOrder`). They read live Shoptet data through a
consumer-owned, **GET-only** contract, `ICustomerOrderSource`. `Adapters.ShoptetApi/CustomerOrders/ShoptetCustomerOrderSource`
implements that contract. `CustomerOrdersMcpTools` wraps the use cases as thin MCP tools. The
permission is checked in the handlers, following the same pattern as Reporting.

## Decisions

- **Live Shoptet, not the `shoptet_raw` mirror.** The mirror syncs nightly (01:30). That is too stale for
  "where is my order", and it has no tracking numbers or status history.
- **A dedicated read-only contract.** `IEshopOrderClient` mixes reads with writes (status, remarks, items,
  invoices). The new contract exposes only GETs, so the use cases cannot write to the store even by mistake.
- **Exact-match email.** Shoptet's `GET /api/orders?email=` filter is exact and case-insensitive
  (shoptet-api.md §3.8, verified 2026-09-22). The handler also checks every returned order's
  e-mail against the input as a second layer of defence. Inputs containing wildcard characters (`*`, `%`, `?`) or failing basic e-mail
  shape are rejected.
- **Order number + e-mail:** both must belong to the same order. On a mismatch, Find returns an empty
  result and Get returns not-found, so the tool never confirms that an order exists for another customer.
- **Data minimisation.** The tools return the order number, date, status, items (name, variant, quantity),
  total and currency, the paid flag, the payment and shipping method names, and tracking (number, URL,
  shipment status). `GetCustomerOrder` also returns the Shoptet-generated history entries (`system=true`: status
  changes), with only the time and text, never the user. The tools never return addresses, phone,
  e-mail, notes or remarks, prices per line, purchase prices, the admin URL or the online payment link.
- **Permission** `Customer_Orders` (read-only) maps to `customer.orders.read`. It is checked in both handlers. Not
  seeded to existing environments, so it must be granted in `/admin/access` after deploy.
- **Limits.** Find returns at most 10 orders (default 5), newest first, and scans at most 4 list pages (200 orders)
  per e-mail. Each order returned costs one detail call and one shipments call. At the default limit of 5 that
  is about 11 calls, which stays well within Shoptet's limits (§3.14).

## Steps (TDD)

1. Add `Customer_Orders` to `access-matrix.json` and regenerate the artifacts with AccessMatrixGen.
2. Add error codes `CustomerOrdersInvalidLookup` (4201, 400) and `CustomerOrderNotFound` (4202, 404).
3. Application: add the contracts (`ICustomerOrderSource` + source models and the DTO classes), plus
   `CustomerOrderAccess`, `CustomerOrderLookupRules` and `CustomerOrderMapper`. Then add the two handlers. Write the handler tests first:
   permission, validation, exact match, mismatch, ordering/limit, field minimisation, and Shoptet failure.
4. Adapter: add `ShoptetCustomerOrderSource` (list by e-mail with paging cap, detail, history, shipments)
   with HTTP-fake tests, and register it via `AddHttpClient`.
5. API: add `CustomerOrdersMcpTools` and register it in `McpModule`, with tool tests for mapping and error translation.
6. Docs: update `docs/integrations/mcp-server.md` (tools, permission, post-deploy grant) and
   `docs/integrations/shoptet-api.md` (a usage note for the endpoints this slice relies on).
7. Validate with `dotnet build`, `dotnet format` and the relevant `dotnet test` filters.
