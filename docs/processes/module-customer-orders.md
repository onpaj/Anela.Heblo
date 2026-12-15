---
process: module-customer-orders
kind: module
module: customer-orders
summary: Read-only lookup of a customer's e-shop orders (status, items, payment, shipping, tracking, status history) for the Customer Care agent over Heblo MCP, by exact order number and/or exact e-mail.
owns: []
verified_at: "74c029175"
related: [module-shoptet-orders, module-shipment-labels]
---

# Customer orders (MCP lookup)

## Purpose
Customer Care drafts replies to customer e-mails with Claude over Heblo MCP. To answer questions such as
"where is my order?", delivery, payment or returns, the agent needs to see that customer's order.
This module reads the order **live from Shoptet** and returns only what is needed for the
reply. It never writes: no status changes, refunds, cancellations or notes.

## Users & screens
No screens. MCP tools `FindCustomerOrders` and `GetCustomerOrder`
(`backend/src/Anela.Heblo.API/MCP/Tools/CustomerOrdersMcpTools.cs`). Permission
`Customer_Orders` (`customer.orders.read`, read-only). Both handlers check it, so the
rule applies to any future entry point as well.

## Processes
No process docs: the module only performs on-demand reads. The flow:
- **FindCustomerOrders** looks up by order number and/or e-mail.
  - With an order number, it fetches that order. If an e-mail is given too, the order's e-mail must match it
    exactly (case-insensitive), otherwise the result is empty.
  - With only an e-mail, it calls `GET /api/orders?email=` (at most 4 pages × 50 orders). It keeps only the orders whose
    e-mail matches exactly, newest first, and takes `limit` of them (default 5, max 10). Each one costs a detail
    call and a shipments call.
- **GetCustomerOrder** fetches one order by number (with an optional e-mail check). On top of the Find fields it returns the
  Shoptet-generated history (`GET /api/orders/{code}/history?system=true`). An e-mail mismatch
  returns the same not-found as a missing order.

Returned fields: order number, created at, status name, total with VAT and currency, paid
flag, payment method name, shipping method name, items (`product`, `product-set`, `gift`,
`service` lines: name, variant, quantity, unit), and tracking (number, URL, shipment status of
active shipments that have tracking). It never returns e-mail, phone, addresses, notes or remarks,
per-line or purchase prices, the admin URL or the online payment link
(`CustomerOrderMapper`, `CustomerOrderDto`).

## Data owned
None. Nothing is stored or cached.

## External systems
Shoptet REST API, GET only, through `ShoptetCustomerOrderSource` (its own typed HttpClient, header
`Shoptet-Private-API-Token`):
- `GET /api/orders?email=&itemsPerPage=50&page=`
- `GET /api/orders/{code}`
- `GET /api/orders/{code}/history?system=true`
- `GET /api/shipments?orderCode=`

A 404 means none (null or empty). The handlers turn any other non-2xx, an unparsable body, or an HttpClient timeout into
`ShoptetApiError` (`CustomerOrderShoptetCalls.IsStoreFailure`). A cancellation requested by the caller is passed through. The shipments call is best-effort:
if it fails, the order is returned with `TrackingUnavailable = true`. Exception messages never carry the query string, so the e-mail never reaches the logs.

## Dependencies
- Reads from: nothing in Heblo. It deliberately does not use `IEshopOrderClient`, which mixes reads with writes.
- Read by: MCP only.

## Known quirks
- Live data: every call hits the production store and shares its rate budget with packing and
  expedition (`shoptet-api.md` §3.14). An e-mail lookup at the default limit costs about 11 requests.
- The `shoptet_raw` reporting mirror is not used. It syncs nightly and has no tracking or history.
- Tracking appears only after the parcel has a carrier label; it comes from Shoptet shipments,
  which Heblo creates in the Balení flow. Orders shipped outside that flow may have none.
- History includes only entries with `system=true` (Shoptet-generated, e.g. status changes).
  Entries written by staff or by Heblo through the API are dropped, because they can hold internal notes.
- E-mail input must be a plain ASCII address: no leading or doubled dots, a TLD of 2+ letters, no `/ # & = * % ?`.
  An IDN domain is accepted only in punycode (`xn--`).
- Cash-desk orders have no e-mail (`shoptet-api.md` §3.16) and can only be found by order number.
- A new permission does not reach existing groups automatically; grant it in `/admin/access`.

## Code entry points
- `backend/src/Anela.Heblo.Application/Features/CustomerOrders/UseCases/FindCustomerOrders/FindCustomerOrdersHandler.cs`
- `backend/src/Anela.Heblo.Application/Features/CustomerOrders/UseCases/GetCustomerOrder/GetCustomerOrderHandler.cs`
- `backend/src/Anela.Heblo.Application/Features/CustomerOrders/CustomerOrderLookupRules.cs`: exact-match and input rules
- `backend/src/Anela.Heblo.Application/Features/CustomerOrders/CustomerOrderMapper.cs`: what leaves Heblo
- `backend/src/Adapters/Anela.Heblo.Adapters.ShoptetApi/CustomerOrders/ShoptetCustomerOrderSource.cs`: Shoptet reads
- `backend/src/Anela.Heblo.API/MCP/Tools/CustomerOrdersMcpTools.cs`: MCP surface
