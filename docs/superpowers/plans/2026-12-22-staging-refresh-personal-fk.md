# staging-refresh: truncate personal tables with FK into copy tables (#4789)

1. Add pure helper `split_fk_into_copy` in `scripts/staging-refresh/refresh.py`: FKs from non-copy tables into planned copy tables are split into `personal` (truncate with the parent) and blockers (staging_owned / ignore / unclassified, still an error; also any non-copy table referencing a truncated personal table).
2. `run()` logs `PLAN <t>: truncated, not copied (FK to copy table <p>)`, adds those tables to the single `TRUNCATE ... RESTART IDENTITY`, and excludes them from the protected-table check. Source is never queried for them.
3. Unit tests (helper, no DB) plus DB tests (run when `PG_TEST_*` is set).
4. One-paragraph rule in the `tables.yml` header.
