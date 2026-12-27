# Terminal product scan (issue #4694)

Goal: Terminal flow to scan a product label → product card (stock, reserve, last stock taking) → box drill-down → stock taking.

## CTO decisions (recorded)
1. **Label content.** Label generation is not in this repo and the catalog has no EAN field, so the
   scanned value is resolved tolerantly as a product code: trimmed, case-insensitive; if it is a URL,
   a `code`/`productCode`/`product`/`sku` query value or else the last path segment is used. EAN lookup
   is not possible with current catalog data (follow-up if EAN labels exist). Unknown → `ProductNotFound`
   rendered with the standard `TerminalError`.
2. **Tile.** New tile "Produkt" (`/terminal/product`); the Inventura (material by lot) tile stays untouched.
3. **Card figures.** Code, name, image, `WarehouseStock`, reserve, last stock taking (+days ago); transport and
   quarantine as secondary (free from `StockData`). E-shop/ordered skipped.

## Tasks
1. BE: `GetTerminalProductCard` use case (Catalog) + `GET api/terminal/product/card` (Warehouse_Logistics). Tests: handler incl. URL extraction.
2. Drill-down reuses `GET api/transport-boxes?state=&productCode=` (no new BE); exact product filter client-side.
3. FE: `useTerminalProductCardQuery`, `ProductScanScreen`, `ProductBoxList`, `StockTakingSheet`; route + tile. Tests.
4. Stock taking reuses `POST /api/StockTaking/submit`; button gated by `manufacture.material_inventory.write`.
5. Docs: `docs/processes/flow-stock-taking.md`; `check.py index`.
