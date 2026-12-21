# Staging refresh: classify orphan table ProductIngredientOrders (#4764)

**Goal:** `refresh.py --dry-run` must not fail on `ProductIngredientOrders` (table removed from the EF model, still in prod and staging), and the "tables missing from tables.yml" error must say where each table was found.

1. `tables.yml`: add `ProductIngredientOrders` to `ignore` with a comment (BoM ordering now in Abra Flexi).
2. `test_refresh.py`: `test_no_stale_explicit_entries` checks `ignore` names against the EF snapshot, so add an explicit `ORPHAN_TABLES` allowance (only that name) and a test that it is classified `ignore`.
3. `refresh.py`: `describe_sides()` formats `Name (prod)`, `Name (staging)` or `Name (prod, staging)`; use it in the unclassified-tables error.
4. Tests: unit test for `describe_sides`; DB test (runs when `PG_TEST_*` is set) checking the error message sides.
