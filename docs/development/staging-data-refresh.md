# Staging data refresh (DB copy)

The refresh runs **only as a local script** (`scripts/staging-refresh/run-local.py`) on a company host whose public IP is allowed in the production PostgreSQL firewall. It is **not** a GitHub Action: GitHub-hosted runners cannot reach production. The workflow `.github/workflows/staging-data-refresh.yml` has only the `checks` job (pull requests touching the tool or the EF snapshot; classification and copy tests against a throw-away Postgres) and holds no secrets. This page covers the **db** step (issue #4738, local run #4756); fixtures, Shoptet mock orders and the verification runbook are separate issues (#4739, #4740, #4741).

## Execution gate (mandatory)
A real or dry run touches production (read) and staging (write). **IT-InfraAdmin runs the script only after Ondra's explicit approval for that run, which states the environment** (production source, staging `Heblo_TST` target). One approval covers one run; ask again for the next. Nobody automates around this gate (no cron, no routine, no CI trigger).

## What it does
Copies the `copy` tables of `scripts/staging-refresh/tables.yml` from production (`Heblo_V3`, read-only role) to staging (`Heblo_TST`) with `refresh.py`:
1. Asserts target database is `Heblo_TST`, source is `Heblo_V3` and the source session is read-only (`default_transaction_read_only=on`). Dry run also opens the target read-only.
2. Lists tables of schema `public` in both databases (from `pg_class`, so the read-only production role sees all tables even without SELECT on them); **any table missing from `tables.yml` fails the run before any write**.
3. Plan per table: columns present in both databases are copied (staging may be a migration ahead). **Person / free-text columns** (usernames, notes, e-mails...) listed under `mask` in `tables.yml` are never read from production: staging gets NULL, or an empty string for NOT NULL text columns. A column type mismatch, a missing table, an unreviewed personal-looking column, or a staging-only NOT NULL column without default is a plan problem. **All-or-nothing: a real run with any plan problem fails before the first write** (a dry run lists the problems and exits non-zero).
4. One staging transaction (any error rolls everything back, including a failed verification, which is done before the commit): `TRUNCATE` all copy tables (no `CASCADE`; a `personal` table with a foreign key into a copy table is truncated in the same statement and logged as `truncated, not copied`, never read from production, while the same foreign key from a `staging_owned`, `ignore` or unclassified table, or a foreign key from any other non-copy table into such a truncated `personal` table, aborts the run instead of wiping data), binary `COPY` in FK order from a REPEATABLE READ source snapshot, sequences reset. Any error rolls everything back.
5. Verifies, before the commit, row counts per copy table and that `staging_owned` (count + hash) and `personal` (count) tables are unchanged; the `personal` tables truncated because of a foreign key into a copy table are excluded from the count check. The volatile `OpenIddict*` tables (written by the live staging app) are excluded from this check; they are never in the copy set.

Logs contain only table names, row counts, column names and constraint names, never row data or connection details.

## Table groups (`tables.yml`)
`copy` operational data without personal data; `personal` never copied; `staging_owned` never overwritten (users, permissions, config, `__EFMigrationsHistory`); `ignore` untouched. `test_refresh.py` fails if an EF-model table is not classified, an entry is stale, or a copy table has a column whose name looks personal / free-text (by, user, person, email, note, text, description, comment, error, content, creator, modifier, owner, author, ...) that is neither `mask`ed nor listed as `reviewed`. The workflow also runs on pull requests that touch `scripts/staging-refresh/**` or the EF snapshot (job `checks` only), so a new entity forces a decision before merge. `refresh.py` repeats the column check against both live databases. **Reviewers: check the `copy` group for personal data.** A foreign key from a copied table to a non-copied one (e.g. a user id) keeps the value as is; if the referenced row does not exist in staging the copy fails with the constraint name and rolls back.

**Config-like copy tables are intentional.** `ManufactureDifficultySettings`, `GiftSettings` and `CarrierCoolingSettings` are business rules, not environment settings (no endpoints, keys or hosts), so a real run deliberately replaces them with production values to keep staging realistic. `LotLabelCalibrations` is a single global row (label pitch and drift of the lot-label media, tuned once by an administrator for all sessions, not per device), so staging takes the production calibration too. Environment-specific configuration (`RecurringJobConfigurations`, `UserDashboardSettings`, users, permissions) is in `staging_owned` and is never overwritten.

**Outlook calendar sync.** `MarketingActions` keeps `OutlookEventId` (not masked). The base config has `MarketingCalendar:PushEnabled=false` and an empty `GroupId`, and the Outlook adapter is the real one only where Microsoft 365 is configured. Before the first real run, confirm that the staging app settings do **not** set `MarketingCalendar:GroupId` / `PushEnabled` to the production calendar; otherwise a staging sync job could update or delete production events through the copied ids.

## Local run
Requirements: `python3` (3.10+), `pip install "psycopg[binary]==3.2.*" "pyyaml==6.*"`, network access to both PostgreSQL servers on TCP 5432 from an allowed IP. `psql` is not needed by the script. For Key Vault lookups: Azure CLI (`az login`, read access to the secrets).

Connection strings (Npgsql style `Host=...;Port=...;Database=...;Username=...;Password=...`), by name only:
- `PROD_DB_READONLY_CONNECTION_STRING`: dedicated production role, SELECT on the `copy` tables only (table names are read from `pg_catalog`, which needs no grant). Key Vault secret name (default): `PROD-DB-READONLY-CONNECTION-STRING`.
- `STAGING_DB_CONNECTION_STRING`: staging `Heblo_TST` (write). Key Vault secret name (default): `STAGING-DB-CONNECTION-STRING`.

They are read from the environment; a variable that is not set is resolved from Azure Key Vault by secret name when `--key-vault <vault>` is given (override names with `--prod-secret-name`, `--staging-secret-name`). Values are never printed, logged, written to disk or passed as arguments: the launcher hands them to `refresh.py` only through the process environment; a failing `az` call reports the secret name only. TLS is mandatory and verified: `SSL Mode` defaults to `verify-full`, `VerifyCA`/`VerifyFull` pass through, `Require` is upgraded to `verify-full`, `Disable`/`Allow`/`Prefer` are rejected.

```bash
# 1. dry run first (the default): prints the plan, writes nothing
python3 scripts/staging-refresh/run-local.py --steps db --key-vault <vault-name>
# 2. real run, only after a clean dry run AND Ondra's approval for this run (see Execution gate)
python3 scripts/staging-refresh/run-local.py --steps db --key-vault <vault-name> --write
```
`--steps` is `all` (default) or `db`; both run the DB copy until fixtures/Shoptet/verify exist. `--dry-run` is accepted for clarity and cannot be combined with `--write`. Running `refresh.py` directly works too (`--dry-run` for the plan), with the same environment variables.

Safety guards (before any write, in `refresh.py`): `SELECT current_database()` on the target must be exactly `Heblo_TST`; the source must be a different database (`Heblo_V3`); the source session must be read-only; the dry run opens the target read-only; any table missing from `tables.yml` aborts. The target is never production. The guards are covered by `test_launcher.py` (no database needed) and the DB tests in `test_refresh.py`.

## TLS root CA
Both servers are verified with `sslmode=verify-full`; this is never relaxed (no fallback to `require`/`prefer`/`disable`). By default the CA is taken from the OS trust store (`sslrootcert=system`). If the machine's store lacks the Azure Database for PostgreSQL root CAs, the connection fails verification and you must provide them:
1. Download the root CAs from the Microsoft documentation "Azure Database for PostgreSQL - Flexible Server: Networking with SSL/TLS" (https://learn.microsoft.com/azure/postgresql/flexible-server/concepts-networking-ssl-tls): **DigiCert Global Root G2** and **Microsoft RSA Root CA 2017**.
2. Concatenate them into one PEM bundle file (for example `~/certs/azure-pg-ca.pem`; convert `.crt` DER files to PEM first if needed).
3. Point the script at the file, either way:
   - environment variable: `export PGSSLROOTCERT=~/certs/azure-pg-ca.pem`
   - option: `python3 scripts/staging-refresh/run-local.py --steps db --sslrootcert ~/certs/azure-pg-ca.pem ...` (also accepted by `refresh.py`).
   The option wins over the variable. Without either, `system` is used.

A configured file that does not exist stops the run with a clear error before any connection is opened. The path is not a secret; connection strings still never go on the command line.

## Local test
`python -m unittest scripts/staging-refresh/test_refresh.py scripts/staging-refresh/test_launcher.py` (needs `psycopg[binary]`, `pyyaml`). DB tests run when `PG_TEST_HOST/PORT/USER/PASSWORD` point to a throw-away Postgres with databases `Heblo_V3` and `Heblo_TST`.
