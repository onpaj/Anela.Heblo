# Product statistics: unified picker + matrix table (#4735)

**Goal:** one product picker grouped by family (checkbox per family and per size), a single matrix table (products × months, Total, Share %), full-width layout. Limit stays 10. Frontend only.

**Decisions (gaps resolved from code):**
- The catalog autocomplete returns no family, so the family is derived client-side from the first 6 characters of the code (`frontend/src/utils/productFamily.ts`, mirrors `CatalogAggregate.ProductFamily`). One place, no API change.
- Family header label = `productName` of the first size in catalog order.
- Family checkbox with more sizes than free slots adds up to the limit and shows the existing limit message.
- Share % of the footer row is 100,0 (or "—" when all totals are 0).

**Tasks (TDD):**
1. `productFamily.ts` + tests (grouping rule, order, single size).
2. `productSelection.ts` (toggle product / family with cap) + tests.
3. `productStatisticsMatrix.ts` (totals, shares) + tests.
4. `ProductPicker.tsx` (search, grouped results, chips, limit message) + tests; wire into `ProductStatisticsFilter`; delete `ProductPickerModal`.
5. Rewrite `ProductStatisticsTable` as one matrix (sticky first column, horizontal scroll, `cs-CZ`), update tests.
6. Validate: `npm run build`, eslint, jest for touched suites.
