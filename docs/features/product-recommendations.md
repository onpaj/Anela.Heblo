# Product Recommendations (Doporučení)

Spec: `docs/superpowers/specs/2026-12-11-product-recommendations-design.md`
Process doc: `docs/processes/module-product-recommendations.md`

## Purpose

Customer care records lasting knowledge about a product family ("suitable for allergic skin", "not recommended during pregnancy", "pairs well with X"). It is customer-care knowledge meant to feed future knowledge-base answers, **not** an internal dated note, so it is deliberately separate from the Journal (Deník): own table, own permissions, own UI.

Recommendations are captured here and used in knowledge-base answers; see `docs/superpowers/specs/2026-12-12-recommendations-in-kb-answers-design.md` and `docs/processes/flow-knowledge-base-ask.md`.

## Family key rule

A recommendation belongs to a product family, not to one size. The key is the first 6 characters of the product code (`CatalogAggregate.ProductFamily`), upper-cased. Every size of a family shows the same list. Lookups are exact match on `(KeyType, ProductKey)`.

## Allowed types

The tab appears in catalog detail for `Product` and `Goods` only, and only for users with the read permission. Materials, semi-products and sets are not supported.

## Permissions

Feature `Customer_ProductRecommendations` ("Doporučení produktů"):

- `customer.product_recommendations.read` - see the tab and list, keyword suggestions
- `customer.product_recommendations.write` - add, edit and delete any recommendation

## Endpoints (`api/product-recommendations`)

| Method | Route | Purpose |
|---|---|---|
| GET | `?productCode=` | Recommendations of the product's family |
| GET | `keywords?search=` | Distinct keywords already used (autocomplete) |
| POST | `` | Create |
| PUT | `{id}` | Update text and keywords |
| DELETE | `{id}` | Soft delete |

Error codes 4101-4106 (see `ErrorCodes.cs`).

## Data model

Table `ProductRecommendations`: `Id`, `KeyType` (enum, `ProductFamily = 1`), `ProductKey` (varchar 50), `Text` (varchar 4000), `Keywords` (`text[]`, GIN index, max 20 per record, 50 chars each, case-insensitive de-duplicated), created/modified by and at, soft delete (`IsDeleted`, `DeletedAt/By`). Index on `(KeyType, ProductKey)`. `KeyType` exists so a future material key (also 6 chars) cannot collide with product families.

## Manual post-deploy step

The permissions are **not seeded into any group**. After deploy, on **staging and prod**, grant `customer.product_recommendations.read` and `.write` to the intended groups in the access-management admin page. Remember that catalog detail itself also requires `products.catalog.read`, which the `Poradenstvi` group lacks unless its members are also in `Zamestnanec`; without it the tab is unreachable.

## Next phase

- ~~Use recommendations in knowledge-base answers (`AskKnowledgeBase`)~~ — done, see `docs/superpowers/specs/2026-12-12-recommendations-in-kb-answers-design.md`.
- Possibly a `Material` key type with full material code in `ProductKey`.
