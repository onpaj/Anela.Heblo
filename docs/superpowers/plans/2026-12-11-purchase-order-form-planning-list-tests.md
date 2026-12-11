# PurchaseOrderForm planning-list coverage (issue #4586)

**Goal:** Cover supplier-name normalisation, planning-item filtering and the
add-from-planning-list fetch/fallback paths of `PurchaseOrderForm` without
changing production behaviour.

## Decisions (unattended run)
- Extract `normalizeSupplierName` and the filter memo body verbatim into
  `frontend/src/components/purchase-orders/form/PurchaseOrderPlanningFilter.ts`
  (as the grooming comment asked); the component's `useMemo` now calls
  `filterPlanningItemsBySupplier`.
- `handleAddFromPlanningList` stays inline. It is tested through the component, with
  `getAuthenticatedApiClient`, the order hooks, the planning-list context, the header and
  the lines all mocked.
- Known gaps are pinned, not fixed: spaced `"s. r. o."`, removal of non-ASCII letters,
  substring false positives, zero-price fallback lines.
- Grooming note correction: the `spol. s.r.o.` rule *is* reachable. After punctuation
  removal `"spol sro"` collapses to `"sro"`. The `s.r.o.`/`a.s.` rules, though, are no-ops by then.

## Tasks
1. Extract helpers → check: `PurchaseOrder` jest suites still pass.
2. Unit tests `__tests__/PurchaseOrderPlanningFilter.test.ts` → check: pass.
3. Component test `pages/__tests__/PurchaseOrderForm.planningList.test.tsx`
   (exact match, no match, missing `materials`, non-ok HTTP, rejected fetch,
   append vs replace first line, supplier toggle) → check: pass.
4. Update `docs/processes/flow-purchase-order.md` known quirks + `verified_at`
   → check: `scripts/process-docs/check.py check` OK.
5. ESLint on touched files, `tsc --noEmit`.
