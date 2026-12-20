# Staging data refresh (DB copy)

Workflow `.github/workflows/staging-data-refresh.yml` (manual `workflow_dispatch`, inputs `steps` = all | db | fixtures | shoptet | verify, `dry_run`, default `true`). This page covers the **db** step (issue #4738); fixtures, Shoptet mock orders and the verification runbook are separate issues (#4739, #4740, #4741).

## What it does
Copies the `copy` tables of `tools/staging-refresh/tables.yml` from production (`Heblo_V3`, read-only role) to staging (`Heblo_TST`) with `refresh.py`:
1. Lists tables of schema `public` in both databases; **any table missing from `tables.yml` fails the run before any write**.
2. Asserts target database is `Heblo_TST`, source is `Heblo_V3` and the source session is read-only (`default_transaction_read_only=on`). Dry run also opens the target read-only.
3. Plan per table: columns present in both databases are copied (staging may be a migration ahead); a column type mismatch, a missing table, or a staging-only NOT NULL column without default **skips that table and ends the run failed**.
4. One staging transaction: `TRUNCATE` all copy tables (no `CASCADE`, so a foreign key from an uncopied table into a copy table aborts instead of wiping data), binary `COPY` in FK order from a REPEATABLE READ source snapshot, sequences reset. Any error rolls everything back.
5. Verifies row counts per copy table and that `staging_owned` (count + hash) and `personal` (count) tables are unchanged.

Logs contain only table names, row counts, column names and constraint names, never row data or connection details.

## Table groups (`tables.yml`)
`copy` operational data without personal data; `personal` never copied; `staging_owned` never overwritten (users, permissions, config, `__EFMigrationsHistory`); `ignore` untouched. `test_refresh.py` fails CI if an EF-model table is not classified or an entry is stale, so a new entity forces a decision. **Reviewers: check the `copy` group for personal data.** A foreign key from a copied table to a non-copied one (e.g. a user id) keeps the value as is; if the referenced row does not exist in staging the copy fails with the constraint name and rolls back.

## Secrets (names only)
- `PROD_DB_READONLY_CONNECTION_STRING`: dedicated production role, SELECT on the `copy` tables only (+ read of `information_schema`/`pg_catalog`). Created by a human / IT-InfraAdmin.
- `STAGING_DB_CONNECTION_STRING`: staging `Heblo_TST` (write). Must exist as a GitHub Actions secret under this name.
Npgsql-style strings (`Host=...;Port=...;Database=...;Username=...;Password=...`). The runner must be able to reach both servers.

## Local test
`python -m unittest tools/staging-refresh/test_refresh.py` (needs `psycopg[binary]`, `pyyaml`). DB tests run when `PG_TEST_HOST/PORT/USER/PASSWORD` point to a throw-away Postgres with databases `Heblo_V3` and `Heblo_TST`.
