# Staging data refresh (DB copy)

Workflow `.github/workflows/staging-data-refresh.yml` (`workflow_dispatch` runs the copy, inputs `steps` = all | db (fixtures, shoptet and verify are added by their own issues), `dry_run`, default `true`; pull requests touching the tool or the EF snapshot run only the `checks` job). This page covers the **db** step (issue #4738); fixtures, Shoptet mock orders and the verification runbook are separate issues (#4739, #4740, #4741).

## What it does
Copies the `copy` tables of `scripts/staging-refresh/tables.yml` from production (`Heblo_V3`, read-only role) to staging (`Heblo_TST`) with `refresh.py`:
1. Asserts target database is `Heblo_TST`, source is `Heblo_V3` and the source session is read-only (`default_transaction_read_only=on`). Dry run also opens the target read-only.
2. Lists tables of schema `public` in both databases (from `pg_class`, so the read-only production role sees all tables even without SELECT on them); **any table missing from `tables.yml` fails the run before any write**.
3. Plan per table: columns present in both databases are copied (staging may be a migration ahead). **Person / free-text columns** (usernames, notes, e-mails...) listed under `mask` in `tables.yml` are never read from production: staging gets NULL, or an empty string for NOT NULL text columns. A column type mismatch, a missing table, an unreviewed personal-looking column, or a staging-only NOT NULL column without default is a plan problem. **All-or-nothing: a real run with any plan problem fails before the first write** (a dry run lists the problems and exits non-zero).
4. One staging transaction (any error rolls everything back, including a failed verification, which is done before the commit): `TRUNCATE` all copy tables (no `CASCADE`, so a foreign key from an uncopied table into a copy table aborts instead of wiping data), binary `COPY` in FK order from a REPEATABLE READ source snapshot, sequences reset. Any error rolls everything back.
5. Verifies, before the commit, row counts per copy table and that `staging_owned` (count + hash) and `personal` (count) tables are unchanged. The volatile `OpenIddict*` tables (written by the live staging app) are excluded from this check; they are never in the copy set.

Logs contain only table names, row counts, column names and constraint names, never row data or connection details.

## Table groups (`tables.yml`)
`copy` operational data without personal data; `personal` never copied; `staging_owned` never overwritten (users, permissions, config, `__EFMigrationsHistory`); `ignore` untouched. `test_refresh.py` fails if an EF-model table is not classified, an entry is stale, or a copy table has a column whose name looks personal / free-text (by, user, person, email, note, text, description, comment, error, content, creator, modifier, owner, author, ...) that is neither `mask`ed nor listed as `reviewed`. The workflow also runs on pull requests that touch `scripts/staging-refresh/**` or the EF snapshot (job `checks` only), so a new entity forces a decision before merge. `refresh.py` repeats the column check against both live databases. **Reviewers: check the `copy` group for personal data.** A foreign key from a copied table to a non-copied one (e.g. a user id) keeps the value as is; if the referenced row does not exist in staging the copy fails with the constraint name and rolls back.

**Config-like copy tables are intentional.** `ManufactureDifficultySettings`, `GiftSettings` and `CarrierCoolingSettings` are business rules, not environment settings (no endpoints, keys or hosts), so a real run deliberately replaces them with production values to keep staging realistic. `LotLabelCalibrations` is a single global row (label pitch and drift of the lot-label media, tuned once by an administrator for all sessions, not per device), so staging takes the production calibration too. Environment-specific configuration (`RecurringJobConfigurations`, `UserDashboardSettings`, users, permissions) is in `staging_owned` and is never overwritten.

**Outlook calendar sync.** `MarketingActions` keeps `OutlookEventId` (not masked). The base config has `MarketingCalendar:PushEnabled=false` and an empty `GroupId`, and the Outlook adapter is the real one only where Microsoft 365 is configured. Before the first real run, confirm that the staging app settings do **not** set `MarketingCalendar:GroupId` / `PushEnabled` to the production calendar; otherwise a staging sync job could update or delete production events through the copied ids.

## Protected environment and secrets (names only)
The `db-copy` job runs in the GitHub environment **`staging-data-refresh`** (required reviewers, deployment branches limited to `main`). Both secrets below are stored in that environment, not as repository secrets, so a dispatched feature branch cannot read them.

- `PROD_DB_READONLY_CONNECTION_STRING`: dedicated production role, SELECT on the `copy` tables only (table names are read from `pg_catalog`, which needs no grant). Created by a human / IT-InfraAdmin.
- `STAGING_DB_CONNECTION_STRING`: staging `Heblo_TST` (write).
Npgsql-style strings (`Host=...;Port=...;Database=...;Username=...;Password=...`). TLS is mandatory and verified: `SSL Mode` defaults to `verify-full` (certificates checked against the system trust store), `VerifyCA`/`VerifyFull` pass through, `Require` is upgraded to `verify-full`, `Disable`/`Allow`/`Prefer` are rejected. The runner must be able to reach both servers.

## Local run
The refresh can run on a company machine instead of the GitHub-hosted runner. The runner's IPs are not allowed in the production PostgreSQL firewall, while the company machine's egress IP is (no firewall change is wanted). `refresh.py` reads the same environment variables as the workflow, so nothing differs between the two ways of running it.

Requirements: `python3` (3.10+) and `pip install "psycopg[binary]==3.2.*" "pyyaml==6.*"`. The `psql` client is **not** needed by the script (it uses `psycopg`); it is only handy for checking connectivity by hand. Network access to both PostgreSQL servers on TCP 5432.

Environment variables (Npgsql-style values, same format as the secrets above; set them in the shell or a secret manager, never commit them or put them on the command line):
- `PROD_DB_READONLY_CONNECTION_STRING`: production, read-only role.
- `STAGING_DB_CONNECTION_STRING`: staging `Heblo_TST`.

```bash
# values come from the secret store; do not echo them
export PROD_DB_READONLY_CONNECTION_STRING=...   # read without echo, e.g. read -rs
export STAGING_DB_CONNECTION_STRING=...
python3 scripts/staging-refresh/refresh.py --dry-run   # plan only, writes nothing
python3 scripts/staging-refresh/refresh.py             # real run, only after a clean dry run
```
A missing or empty variable fails with its name (never its value). Output contains only table names, counts and column names. The safety checks (target must be `Heblo_TST`, source read-only, classification complete) apply identically. Do the dry run first; a real run writes to staging only.

**GitHub workflow status:** `staging-data-refresh.yml` is unchanged and still works for the `checks` job on pull requests. Its `db-copy` job (workflow_dispatch) fails on a GitHub-hosted runner at the production connection until the runner can reach production; use the local run for the actual refresh.

## Local test
`python -m unittest scripts/staging-refresh/test_refresh.py` (needs `psycopg[binary]`, `pyyaml`). DB tests run when `PG_TEST_HOST/PORT/USER/PASSWORD` point to a throw-away Postgres with databases `Heblo_V3` and `Heblo_TST`.
