# Product Recommendations (Doporučení) — Design

**Date:** 2026-12-11
**Status:** Draft for approval

## Intent and why

Customer care knows things about our products that hold for a whole product line, not for one size: "suitable for allergic skin", "not recommended during pregnancy", "pairs well with X". Today that knowledge lives in people's heads. We want a place to record it per **product family** so that later the knowledge-base answers (RAG / `AskKnowledgeBase`) can use it to answer customers better.

This is **customer-care knowledge**, deliberately separate from the **Journal** (Deník). The Journal holds internal, dated notes that are surfaced across the app (charts, journal page). Recommendations are lasting facts about a product family meant to feed customer-facing answers. They must not share storage, permissions, or UI with the Journal.

This design covers **capturing** recommendations only. Feeding them into the knowledge base is a later, separate piece of work.

## Goals

- A new **"Doporučení"** tab on the catalog product detail, shown for `ProductType.Product` and `ProductType.Goods` only.
- The tab lists all recommendations for the product's family. Every size of a family shows the same list.
- Users with write permission can **add, edit and delete** any recommendation (not only their own).
- Each recommendation has: free text, free-text keywords, created by/at, last modified by/at.
- Keyword entry suggests keywords already used anywhere, to limit near-duplicates.

## Non-goals

- Using recommendations in knowledge-base search/answers (next phase).
- Recommendations for Materials, SemiProducts or Sets (the data model must not block materials later; see "Key").
- Edit history / versioning. Only "last modified by/at" is kept.
- Managed tag list, tag colours, tag admin.
- A standalone list page of all recommendations across products.

## Anti-goals

- Mixing this with Journal data, permissions or UI.
- Making customer care manage a central keyword catalogue.
- Wrong advice that only its author can fix.

## Decisions (made with Ondra)

| Topic | Decision |
|---|---|
| UI placement | New tab on product detail (not a card) |
| Product types | Product + Goods. Not Material, SemiProduct, Set |
| Family key | First 6 characters of the product code (existing `CatalogAggregate.ProductFamily`), for both Product and Goods |
| Permissions | New pair `customer.product_recommendations.read` / `.write`; not seeded into any group, Ondra assigns them manually |
| Who can edit/delete | Anyone holding the write permission, any record |
| Delete | Soft delete (IsDeleted + DeletedAt/By), hidden from UI |
| History | None; only last modified by/at |
| Keywords storage | Approach A: Postgres `text[]` column on the record |

## Approaches considered

- **A. Keywords as a `text[]` column on the recommendation row (chosen).** One table, keywords saved atomically with the record, "distinct keywords used" is a single `unnest` query, GIN-indexable for later keyword search. Moving to B later is a simple migration.
- **B. Child table of keyword rows.** More relational and reportable, but adds a table, replace-on-save logic, and joins on every read for no benefit we need now.
- **C. Shared managed tag list (like Journal tags).** Rejected: contradicts "free text, no management".

## Design

### Data model

New table `ProductRecommendations` (follow existing schema/naming conventions of the persistence project):

| Column | Type | Notes |
|---|---|---|
| Id | int, PK, identity | |
| KeyType | int enum, required | `ProductFamily = 1` only for now. A future `Material` value keeps material codes (also 6 chars, e.g. `AKL001`) from colliding with product families. Part of every lookup and of the index `(KeyType, ProductKey)`. *(Claude's call, from the design review.)* |
| ProductKey | varchar(50), required | For products/goods: the 6-char family, upper-cased. Named generically so a future material version can store a full material code here. Lookup is exact match. |
| Text | varchar(4000), required | Free-text recommendation (Czech). Plain text, no rich formatting. |
| Keywords | text[], required, default `{}` | Free-text keywords. GIN index (cheap now, needed for the KB phase). |
| CreatedAt / CreatedByUserId / CreatedByUsername | | Same shapes as `JournalEntry` |
| ModifiedAt / ModifiedByUserId / ModifiedByUsername | nullable until first edit | |
| IsDeleted / DeletedAt / DeletedByUserId / DeletedByUsername | | Soft delete; all queries filter `IsDeleted = false` |

Domain entity `ProductRecommendation` lives in its own feature folder (`Domain/Features/ProductRecommendations`), not under Journal or Catalog. It owns normalisation:

- `KeyType`: required; only `ProductFamily` is accepted now.
- `ProductKey`: trimmed, upper-cased, required.
- `Text`: trimmed, required, max 4000.
- `Keywords`: each trimmed, empty ones dropped, case-insensitive de-duplicated (first spelling wins), each max 50 chars, at most 20 per record. Original casing is kept for display.

### Key derivation

The client sends the **product code** it is looking at, never the key. The backend derives the key with the same rule as `CatalogAggregate.ProductFamily` (first 6 chars, or the whole code if shorter) and reuses that logic rather than re-implementing it. The backend also checks that the product exists in the catalog and is Product or Goods; otherwise it returns a validation error. This keeps "what the key is" in one place for when materials arrive.

### Backend (vertical slice `Application/Features/ProductRecommendations`)

MediatR handlers + one MVC controller `ProductRecommendationsController`, route `/api/product-recommendations`:

| Endpoint | Purpose | Permission |
|---|---|---|
| `GET ?productCode=X` | List non-deleted recommendations for X's family, newest first | read |
| `POST` `{productCode, text, keywords[]}` | Create | write |
| `PUT /{id}` `{text, keywords[]}` | Update text/keywords (family cannot be changed) | write |
| `DELETE /{id}` | Soft delete | write |
| `GET /keywords?search=abc` | Distinct keywords from non-deleted records, case-insensitive prefix/contains match, max 20 | read |

- DTOs are classes (not records), responses inherit `BaseResponse`, new error codes go into the ErrorHandlingTests range + Czech i18n (see project gotchas).
- Input validation inside the handlers, returning 41XX error codes with Czech messages. Not FluentValidation, because `ValidationBehavior` throws a generic 400 without a translatable code.
- Editing or deleting a record that doesn't exist or is already deleted returns a not-found error.
- Concurrency: last write wins (low edit volume, tiny team).

### Permissions

New feature in `access-matrix.json`: `customer.product_recommendations` with `.read` and `.write`, in the customer area next to `customer.knowledge_base`. Regenerate via AccessMatrixGen.

Do **not** add the new permissions to any `seedGroups` entry in `access-matrix.json`. Ondra assigns them to groups manually after deploy (also on staging). State this in the PR description. Note for the assignment: the tab lives on catalog detail, which requires `products.catalog.read`; the customer-care group `Poradenstvi` doesn't have it on its own (only via `Zamestnanec` membership).

The API endpoints require only the recommendations permissions, not `products.catalog.read`. This is a deliberate decision (PR #4702 review): a product-code lookup revealing that a code exists is acceptable. The catalog read requirement applies only to the UI tab, because it lives on catalog detail.

### Frontend

- `CatalogDetailTabs`: new tab `"recommendations"`, label **Doporučení**, icon e.g. `MessageSquareHeart` or `Lightbulb` (lucide), visible when `item.type` is Product or Goods **and** the user has `customer.product_recommendations.read`.
- `tabs/RecommendationsTab.tsx`: header "Doporučení pro rodinu {KEY} ({count})" and an "Přidat doporučení" button (only with write permission). List of cards, each with the text (whitespace preserved), keyword chips, "Přidal {user} {date}" and, when present, "Upraveno {user} {date}". Edit / delete icons appear with write permission. Delete asks for confirmation through the app's in-page confirm pattern, not a browser dialog. Empty state text when none exist.
- Add/edit happens in a modal like the Journal one: a textarea for the text, and a keyword chip input (Enter or comma adds a chip, × removes it, dropdown suggestions from `/keywords`).
- Hooks in `api/hooks/useProductRecommendations.ts` (React Query) call the generated client through `getAuthenticatedApiClient()` and invalidate the list and keyword queries after mutations.
- Follow `docs/design/ui_design_document.md` and dark-mode classes as in existing tabs.

Sketch:

```
[Základní info] [Historie] [Marže] [Složení] [Deník] [Doporučení]
──────────────────────────────────────────────────────────────────
 💡 Doporučení pro rodinu AKL001 (2)              [+ Přidat doporučení]

 ┌───────────────────────────────────────────────────────────── ✎ 🗑 ┐
 │ Vhodné i pro citlivou a alergickou pleť, neobsahuje parfemaci.     │
 │ [alergie] [citlivá pleť] [bez parfemace]                           │
 │ Přidala Jana N. 3. 12. 2026 · Upraveno Petr K. 10. 12. 2026         │
 └────────────────────────────────────────────────────────────────────┘
```

### Testing

- Domain unit tests: key derivation, normalisation (trim, dedupe keywords case-insensitively, limits), soft delete.
- Handler tests: create/update/delete/list/keywords, product-type rejection, not-found on deleted.
- Persistence: `text[]` + GIN mapping is Postgres-specific. Verify it with an Integration-category test on real Postgres (InMemory can't run array queries meaningfully), and keep handler tests independent of array SQL where possible.
- Controller permission attributes covered by the existing access-matrix contract tests.
- FE: RecommendationsTab render (empty, list, no write permission hides actions), modal keyword chip behaviour, tab visibility by product type.
- E2E: one catalog spec (add → edit → delete) in `frontend/test/e2e/catalog/`, using fixtures.

### Docs

- New feature doc `docs/features/product-recommendations.md`.
- If the process-docs CI check treats this module as owned code, add a `docs/processes/module-product-recommendations.md` (user workflow with side effects) and run `python3 scripts/process-docs/check.py index`.

## Left to the builder

- Exact icon, Czech copy wording, and modal layout details within the design system.
- Exact text/keyword length limits if existing conventions suggest different values.
- Whether to put a `ProductKey` helper on a shared catalog utility or in the new module, as long as it reuses the existing family rule.
