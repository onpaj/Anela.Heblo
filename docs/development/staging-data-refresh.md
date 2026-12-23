# Staging data refresh (DB copy)

The refresh runs **only as a local script** (`scripts/staging-refresh/run-local.py`) on a company host whose public IP is allowed in the production PostgreSQL firewall. It is **not** a GitHub Action: GitHub-hosted runners cannot reach production. The workflow `.github/workflows/staging-data-refresh.yml` has only the `checks` job (pull requests touching the tool or the EF snapshot; classification, copy and fixture tests against a throw-away Postgres) and holds no secrets. This page covers the **db** step (issue #4738, local run #4756) and the **fixtures** step (issue #4739); the **shoptet** step (mock orders, issue #4740) is described below; the **verify** step and the monthly runbook (issue #4741) are described below and in `docs/processes/flow-staging-data-refresh.md`.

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

## Fixtures step (`--steps fixtures`)
Modules with personal data (the `personal` group of `tables.yml`) are never copied from production, so staging would have no data for them and the E2E tests that need it would skip. `scripts/staging-refresh/fixtures.py` seeds **fictitious, versioned** data from the SQL files in `scripts/staging-refresh/fixtures/`, in ONE staging transaction (any error rolls everything back):

| File | Replaces the whole content of | Rows |
|---|---|---|
| `01_meetings.sql` | `MeetingTranscripts`, `MeetingAccessGrants`, `ProposedTasks` | 5 meetings, 15 tasks, grants for the Restricted meeting for every active `AppUsers` row |
| `02_smartsupp.sql` | `SmartsuppContacts`, `SmartsuppConversations`, `SmartsuppMessages` (and `SmartsuppConversationPresences`, which reference conversations) | 10 contacts and conversations, 30 messages |
| `03_issued_invoices.sql` | `IssuedInvoices`, `IssuedInvoiceSyncData`, `ClassificationHistory` | 5 invoices, 5 sync records, 6 classification history rows |
| `04_packages.sql` | `Packages` | 6 packages |
| `05_overtime.sql` | `OvertimeEmployees`, `OvertimeMonthlyStatements`, `OvertimeAdjustments` | 2 employees, statements for the 2 previous months, 1 adjustment |
| `06_transport_boxes.sql` | adds rows to the `copy` tables `TransportBoxes`, `TransportBoxItems`, `TransportBoxStateLogs` | one box per state (New, Opened, InTransit, Received, Stocked) that has none after the copy; a re-run deletes only its own boxes (id >= 900000 and code `FXTnnn`) with their items and state logs |

Rules: only invented data (`Test Customer NN`, `testNN@example.com`, `example.com`; no real person, e-mail, phone or address, and no production row as a template; `test_fixtures.py` checks e-mail, phone and URL patterns, a reviewer checks the rest). The only real values are the `UserEmail` / `UserDisplayName` of the grants, which are read from the staging-owned `AppUsers` at run time (never committed, `AppUsers` and permissions are not changed). IDs are stable (fixed GUID prefixes, ids from 900001, string ids `fixture-...` / `FIXTURE-...`) and listed in `docs/testing/test-data-fixtures.md`. Dates are relative to the run day (midnight UTC), so data does not age out of 100-day windows and two runs on the same day give identical rows. Re-running is idempotent (delete + insert).

`MAS001001M` (batch planning) comes from the Abra Flexi catalog, not from a database table, so the fixtures cannot seed it; a dry run and a real run both print a reminder. `BankStatements` is not seeded: no E2E test reads it. Transport box states: the E2E doc says Created/Packed/Sent/Received/Stocked; the stored states are the `TransportBoxState` values, so the fixtures use `New`, `Opened`, `InTransit`, `Received`, `Stocked`.

The step needs **only** `STAGING_DB_CONNECTION_STRING` (never production). The dry run opens the target read-only and prints the plan (file, table, current row count); a real run is gated like the db step (see Execution gate).

## Shoptet step (`--steps shoptet`)
Staging reads sales from the Shoptet **test store 780175**, which has few, old orders, so sales/consumption charts are empty. `scripts/staging-refresh/shoptet_orders.py` replaces a batch of **mock orders** spread over the last 100 days (default 20 per day, `--days`, `--per-day`). It is **never part of `--steps all`** (it writes to an external system) and is a separate run with its own approval.

- **Dry run by default.** It reads the store (products, statuses, payment and shipping methods, previous batch) and prints counts: usable product codes, skipped codes, previous batch size, orders to create. A real run needs `--write`, a clean dry run and Ondra's explicit approval that names the environment (Shoptet test store 780175). IT-ShoptetExpert or IT-InfraAdmin runs it, never IT-Dev.
- **Hard store guard.** Before any other call, `GET /api/eshop` must report `contactInformation.eshopId == 780175`; any other store (production anela.cz is 269953) stops the run. The API host is fixed in the code.
- **Token.** `SHOPTET_TEST_API_TOKEN` (environment variable, or Key Vault secret `SHOPTET-TEST-API-TOKEN` with `--key-vault`, override with `--shoptet-secret-name`). The token of store 780175 only. Never printed or passed as an argument.
- **Inputs (files, no customer data).** `--weights-file` CSV `code,quantity`: quantities per product code sold in production over the last 100 days (aggregate produced by whoever runs the step, from a read-only query; no order or customer data). `--abra-codes-file`: product codes that exist in the Abra test company (CSV with a `code` column, or one per line). Only codes in the weights file, in the test store (visible, non-set variants with a price) and in the Abra list are used; weighted codes that are not usable are listed as skipped.
- **Batch.** Each order has 1-5 product lines (random choice weighted by the quantities), invented customer `Test Customer NNNNNN` / `mock+NNNNNN@example.com`, a payment and a shipping method of the store, `externalCode` `MOCK-STG-NNNNNN`, e-shop remark `MOCK-STAGING-REFRESH`, `creationTime` back-dated over the window, and a status mix (about 80 % completed, rest processing/new/cancelled, resolved by name from `orderStatuses`).
- **Replace, no duplicates.** A real run first deletes the previous batch, identified by **both** an e-mail matching `mock+<digits>@example.com` **and** the marker in `notes.eshopRemark`, then creates the new one. A run that stopped half-way is repaired by running the step again. The list does not return `notes.eshopRemark`, so each order with a mock e-mail is confirmed with `GET /api/orders/{code}?include=notes` (one extra request per candidate; orders with other e-mails are never fetched). Rate: 3 requests/s (the token is shared with Heblo), 429 retried with back-off.
- **Back-dating.** The `POST /api/orders` OpenAPI schema documents `creationTime` ("time of order creation, optional, current time is the default"). It has **not** been written to the live store yet: the first approved run must confirm it (the step prints a back-dating check after a write; if it says `NOT confirmed`, orders are dated "now" and the 100-day window fills only over time, and the fallback is to be agreed with Ondra). Not verified here: whether billing/shipping lines accept price 0 without a `code` (a 422 would show on the first order; the run stops at the first failure).
- **Not done here:** aligning the 780175 catalog with production, stock, price lists, Heblo's `shoptet_raw` mirror (out of scope of #4740). Check on staging after a run: Catalog sales/consumption of a top product show data for the last 100 days (acceptance criterion 5; run after Heblo has synced orders from Shoptet).

```bash
python3 scripts/staging-refresh/run-local.py --steps shoptet --weights-file weights.csv --abra-codes-file abra.csv --key-vault <vault-name>          # dry run
python3 scripts/staging-refresh/run-local.py --steps shoptet --weights-file weights.csv --abra-codes-file abra.csv --key-vault <vault-name> --write  # only after approval
```

## Verify step (`--steps verify`)
Read-only check of a finished refresh (issue #4741). It **never writes**: both database sessions are opened read-only (`assert_safety` with the dry-run rule: `Heblo_V3` source read-only, `Heblo_TST` target read-only), the Shoptet calls are GET only, and `--write` is rejected. It is never part of `--steps all`. It is a local step like the others (the workflow has no secrets and GitHub runners cannot reach production), so it needs no write approval; as it reads production and staging, the person running it uses the same connection strings as the db step. It prints a Markdown summary (a per-check table with counts and status only; no row data, no secrets) and exits 1 when any check is `FAILED`; `--summary-file PATH` also writes it to a file.

| Check | Fails when |
|---|---|
| `rows <table>` for every `copy` table | `abs(production - staging)` is larger than the allowance: `max(--tolerance-min-rows (25), --tolerance-percent (0.5) % of production)`. This is the stand-in for "rows created during the run" (production and the live staging app keep writing while the copy runs). Staging rows of the fixture transport boxes (id >= 900000, code `FXTnnn`, with their items and state logs) are not counted. A table missing on either side fails. |
| `fixture <table>` for every non-`copy` table a `fixtures/*.sql` file inserts into | the table has no rows in staging |
| `fixture transport box states` | one of `New`, `Opened`, `InTransit`, `Received`, `Stocked` is missing in `TransportBoxes` |
| `Shoptet mock orders` | the token (`SHOPTET_TEST_API_TOKEN`) is set and the test store 780175 holds no mock order (same marker and e-mail rule as the shoptet step; the store id is checked first). Without the token the row is `SKIPPED`, shown in the summary. |
| `API /health`, `API catalog list`, `API manufacture orders`, `API transport boxes`, `API purchase orders` | HTTP status is not 200, or (read endpoints) the answer carries no non-empty list or positive `totalCount`. The staging API URL is `--api-url` (default `https://heblo.stg.anela.cz`). Credentials, by name: `STAGING_API_BEARER_TOKEN`, or `E2E_CLIENT_ID` + `E2E_CLIENT_SECRET` + `AZURE_TENANT_ID` (client-credentials token, the same service principal the nightly E2E uses). Without credentials the four read calls fail. |

```bash
python3 scripts/staging-refresh/run-local.py --steps verify --key-vault <vault-name> --summary-file verify.md
```
Mock-order count: `find_previous_batch` reads one order detail per order whose e-mail looks like `mock+<digits>@example.com` (a few hundred GETs at 3 requests/s).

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
`--steps` is `all` (default: db, then fixtures; fixtures only run when the copy succeeded), `db` or `fixtures`:
```bash
python3 scripts/staging-refresh/run-local.py --steps fixtures --key-vault <vault-name>          # dry run
python3 scripts/staging-refresh/run-local.py --steps fixtures --key-vault <vault-name> --write  # only after approval
```
`--dry-run` is accepted for clarity and cannot be combined with `--write`. Running `refresh.py` directly works too (`--dry-run` for the plan), with the same environment variables.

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
`python -m unittest scripts/staging-refresh/test_refresh.py scripts/staging-refresh/test_launcher.py scripts/staging-refresh/test_fixtures.py scripts/staging-refresh/test_shoptet_orders.py scripts/staging-refresh/test_verify.py` (needs `psycopg[binary]`, `pyyaml`). DB tests run when `PG_TEST_HOST/PORT/USER/PASSWORD` point to a throw-away Postgres with databases `Heblo_V3` and `Heblo_TST`. The fixture DB tests build the fixture tables from the EF model snapshot, so a renamed column or a new NOT NULL column without default breaks them.
