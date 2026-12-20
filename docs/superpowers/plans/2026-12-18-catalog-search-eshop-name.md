# Catalog search matches the Shoptet product name (#4733)

Spec: https://github.com/onpaj/Anela.Heblo/issues/4733 (Paperclip ANE-276).

## Steps
1. `CatalogAggregate.EshopProductName` (+ `EshopProductNameNormalized`, same pattern as the suffix). `Clone()` is `MemberwiseClone`, so the value survives the clone-previous-aggregate merge; no extra code needed.
2. `CatalogMergeService.MergeEshopData`: always assign `Name [+ VariantName]`, null when the code is missing from the sweep (no stale value).
3. `GetCatalogListHandler`: add `EshopProductNameNormalized.Contains(...)` to the `SearchTerm` and `ProductName` branches.
4. `CatalogItemDto.EshopProductName` (AutoMapper maps by name).
5. MCP `searchTerm` descriptions of `GetCatalogList` and `GetAutocomplete`.
6. Tests (AC 9): handler (with/without diacritics, ProductName filter, no regression for items without Shoptet name), merge (set with variant, clear).

## Decisions
- Variant name is appended with a single space, blank parts skipped.
- No change to `CatalogAggregateSnapshotMapper` or other adapters (per spec).
- Not touched: frontend, process docs (no new sync or data feed; existing Shoptet sweep unchanged).
