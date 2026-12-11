---
process: module-product-recommendations
kind: module
module: product-recommendations
summary: Customer-care recommendations (text plus keywords) recorded per product family on the catalog detail, kept as future knowledge-base input.
owns: []
verified_at: "3530b9b04"
related: []
---

# Product recommendations (Doporučení)

## Purpose
Customer care records lasting facts about a product line ("suitable for allergic skin", "not
recommended during pregnancy") once per product family, so every size shows them. They are meant
to feed knowledge-base answers in a later phase; today they are only captured and displayed. This
is deliberately separate from the Journal.

## Users & screens
Permission: feature `Customer_ProductRecommendations`, roles `customer.product_recommendations.read`
(view tab, keyword suggestions) and `.write` (add/edit/delete any record). Not seeded to any group.

| Where | Route / place | What users do |
|---|---|---|
| Catalog detail → tab **Doporučení** | `RecommendationsTab` in `CatalogDetailTabs` | Shown for Product and Goods with read permission. List the family's recommendations, add/edit in a modal (text up to 4000 chars, up to 20 keywords with autocomplete), delete with an inline confirm. |

No MCP tool, no dashboard tile.

## Processes
Plain CRUD, no scheduled jobs, no background tasks, no external systems, so no process docs:
create, update, soft delete, list by family, list distinct keywords.

## Data owned
- `ProductRecommendations` — one row per recommendation: key type + product key (6-char upper-cased family), text, `text[]` keywords, audit fields, soft-delete flags.

## External systems
None.

## Dependencies
Reads the product family from the catalog (`ProductFamily`, first 6 chars of the code). Nothing reads
from this module yet; the knowledge base is the planned consumer.

## Known quirks
- Permissions are not granted to any group by the seeder (bootstrap-only); grant them by hand on staging and prod.
- The API requires only `customer.product_recommendations.*`, not `products.catalog.read` (deliberate; a product-code lookup can reveal that a code exists, which is acceptable).
- Catalog detail needs `products.catalog.read`, which `Poradenstvi` lacks unless its members are also in `Zamestnanec`.
- Keyword uniqueness is case-insensitive per record; the first spelling wins.
- Keyword autocomplete (`GetDistinctKeywordsAsync`) runs as one raw SQL query (`unnest` + `DISTINCT ON (lower(...))` + `LIMIT`), so it never loads the whole table. Across records the spelling from the oldest record wins; suggestions sort by `lower()` in the database collation, not by Czech culture rules.

## Code entry points
- `backend/src/Anela.Heblo.Domain/Features/ProductRecommendations/ProductRecommendation.cs` — entity and input normalisation
- `backend/src/Anela.Heblo.Application/Features/ProductRecommendations/` — handlers, contracts, family key resolver
- `backend/src/Anela.Heblo.API/Controllers/ProductRecommendationsController.cs` — endpoints
- `frontend/src/components/catalog/detail/tabs/RecommendationsTab/` — tab UI
