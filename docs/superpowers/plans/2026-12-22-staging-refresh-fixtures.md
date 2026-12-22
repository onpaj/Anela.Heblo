# Staging refresh: seed fixtures for personal-data modules (#4739)

Spec: https://github.com/onpaj/Anela.Heblo/issues/4739 (Paperclip ANE-551).

## Adaptation of the spec
The refresh is no longer a workflow (only the `checks` job remains), so "workflow step `fixtures`" becomes
`run-local.py --steps fixtures` (and `--steps all` = db, then fixtures). No `workflow_dispatch`, no db-copy job re-added.
Running it against staging is IT-InfraAdmin work after Ondra's per-run approval; nothing here writes to staging.

## Decisions
- Fixtures are plain SQL files (`scripts/staging-refresh/fixtures/NN_*.sql`) applied by `fixtures.py` in one staging
  transaction: delete + insert with stable ids (idempotent). No new dependencies, reviewable as data.
- Dates use `CURRENT_DATE` (midnight UTC) minus an offset: relative to the run day, and identical for two runs on the same day.
- The fixtures step needs only the staging connection string (never production); dry run is read-only and reports the plan.
- Grants for the restricted meeting are generated from `AppUsers` (staging-owned, unchanged) at run time.
- Transport boxes (`copy` tables): add a box only for states without any box after the copy. The doc's states
  (Created/Packed/Sent) are the enum values New/Opened/InTransit. Ids 900001+.
- `MAS001001M` is an Abra Flexi catalog item, not a DB row: not seedable; the run prints a reminder and the docs say so.
- `BankStatements`: no E2E test uses it, so it is not seeded.

## Steps (each verified by tests)
1. `fixtures/*.sql` for meetings, Smartsupp, issued invoices + classification history, packages, overtime, transport boxes.
2. `fixtures.py` runner (guard on `Heblo_TST`, read-only dry run, one transaction, counts-only output).
3. `run-local.py`: `--steps fixtures|db|all`; fixtures never needs or resolves the production variable.
4. `test_fixtures.py` (pure content checks + DB tests with tables built from the EF snapshot: idempotency, row counts, rollback,
   missing table, transport box states) and `test_launcher.py` additions; add to the `checks` job.
5. Docs: `staging-data-refresh.md`, `test-data-fixtures.md` (fixture ids), `e2e_test_data_requirements.md`.

## Review notes
- Thufir round 1-4 (head fc0a8851 .. 4922c078): fixture value checks tightened and shared with the rejection test; the MAS001001M note is printed in the dry run too; the transport box cleanup deletes only fixture boxes (id >= 900000 and code `FXT%`) with their items and state logs.
