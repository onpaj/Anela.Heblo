---
process: flow-staging-data-refresh
kind: workflow
module: staging-refresh
summary: Monthly (and on-demand) refresh of the Heblo staging environment — announce, manual Abra Flexi test-company restore by a human, approved database copy + fixtures + Shoptet mock orders run locally, read-only verification, nightly E2E comparison.
owns:
  - scripts/staging-refresh/**
  - .github/workflows/staging-data-refresh.yml
verified_at: "443b46541"
related: []
---

# Staging data refresh (runbook)

## Purpose
Keeps staging (`https://heblo.stg.anela.cz`, database `Heblo_TST`, Abra Flexi test company `anela_cosmetics_test`, Shoptet test store 780175) realistic enough that testing and the nightly E2E run on data instead of skipping. Used by IT-Tester, IT-Dev and Ondra. Tool details: `docs/development/staging-data-refresh.md`.

## Trigger
- **Monthly**, and **on demand** before larger testing. The monthly reminder is a Paperclip routine (not a GitHub cron); it only creates the refresh task, it never runs a write step.
- A refresh is a Paperclip task. The owner of that task (CTO, or whoever asked for it) drives the steps below and records each confirmation on it.
- **Approval gate (all write steps).** Every real run of `db`, `fixtures` and `shoptet` needs Ondra's **explicit approval that names the environment** (db and fixtures: production read, staging `Heblo_TST` write; shoptet: Shoptet test store 780175). One approval covers one run. The runs are done by IT-InfraAdmin (db, fixtures) and IT-ShoptetExpert or IT-InfraAdmin (shoptet), never IT-Dev. The `staging-data-refresh.yml` workflow has only the `checks` job and no secrets; there is no workflow to start for the refresh itself.

## Data flow
Step 0 announce → Step 1 Abra restore (human) → Step 2 database copy and fixtures (approved) → Step 3 Shoptet mock orders (approved) → Step 4 verify (read-only) → Step 5 nightly E2E comparison. Each step can be re-run alone.

### Step 0 — Announce
Post "Staging is being refreshed, do not test on staging until it is done" on the refresh task and tell IT-Tester (through the CTO). Staging is not used for testing until Step 4 is green. Do not deploy PRs to staging meanwhile.

### Step 1 — Abra Flexi test company (human)
Done by a person with administrator rights on the FlexiBee server `petra-tesarikova.flexibee.eu` (Ondra, or whoever he names). Nobody else, and no agent, restores or changes Flexi companies. The links below are the FlexiBee server pages; the names of the menu items are those of the FlexiBee web client, check them on the first run and correct this page.
1. Open https://petra-tesarikova.flexibee.eu/ and sign in as an administrator.
2. Make a fresh backup of the **production** company (the company the Heblo production app uses; the production company id is in the production Key Vault, not here): open the company, then *Správa firmy / Zálohování* and create a backup (or take the newest daily backup if it is from today).
3. Restore that backup **as company `anela_cosmetics_test`** (replacing the old content): company list at https://petra-tesarikova.flexibee.eu/ → *Obnovit firmu ze zálohy* → choose the backup, set the id to `anela_cosmetics_test`. Confirm the target is the **test** company, never the production one. Check afterwards that https://petra-tesarikova.flexibee.eu/c/anela_cosmetics_test opens with today's data.
4. Check the API user `heblo` in the **test** company (company → *Nastavení / Uživatelé a práva*): it must exist, be active, and keep the same rights as in production (read and write of price lists, products, stock, invoices, issued/received documents that Heblo uses). A restore copies production users and may reset passwords: if `heblo` fails to sign in, reset its password in the test company and tell IT-InfraAdmin to update the staging Key Vault secret (secret name only in the task).
5. Disable outgoing actions in the test company (company → *Nastavení*): sending e-mail (SMTP / automatic mailing of documents), bank connections (online banking import and payments), automatic exports and scheduled jobs (*Automatické akce / Plánované úlohy*), and any webhook or change-notification (*Webhooky*) that points to a production URL. Nothing in the test company may e-mail a customer or move money.
6. Confirm on the refresh task: restore time, backup date, `heblo` user checked, outgoing actions disabled.

### Step 2 — Database copy and fixtures
IT-InfraAdmin, after Ondra's approval (environment named: production source read-only, staging `Heblo_TST` target). First a dry run, then `--write`:
```bash
python3 scripts/staging-refresh/run-local.py --steps all --key-vault <vault-name>          # dry run
python3 scripts/staging-refresh/run-local.py --steps all --key-vault <vault-name> --write  # only after approval
```
`all` is the database copy, then the fixtures. Either can be repeated alone (`--steps db`, `--steps fixtures`). Prerequisite: the host runs from an IP allowed in the production PostgreSQL firewall (see the tool page).

### Step 3 — Shoptet mock orders
IT-ShoptetExpert or IT-InfraAdmin, after a separate approval naming the Shoptet test store 780175 (production www.anela.cz, project 269953, is never touched). Inputs are the product weights (aggregate, no customer data) and the product codes that exist in the restored Abra test company, so this step comes after Step 1. Dry run first, then `--write`; commands in the tool page, section "Shoptet step". After a write, wait for Heblo to sync the orders and check that the sales chart of a top product shows the last 100 days.

### Step 4 — Verification (read-only)
```bash
python3 scripts/staging-refresh/run-local.py --steps verify --key-vault <vault-name> --summary-file verify.md
```
Read-only: needs no write approval. Post the summary table (counts and statuses, no data) on the refresh task. The refresh is accepted only when no row is `FAILED`. `SKIPPED` (no Shoptet token) must be explained on the task. What each row checks: tool page, section "Verify step". If a row count differs, rerun Step 2 (the allowance covers rows created while the copy ran, not a failed copy).

### Step 5 — Nightly E2E, skipped tests
1. Start https://github.com/onpaj/Anela.Heblo/actions/workflows/e2e-nightly-regression.yml (*Run workflow*, branch `main`, empty test pattern = all tests).
2. When it ends, open the run and its test summary and note the number of skipped tests. Compare with the last scheduled run before the refresh (same workflow page, a run from the day before). Skipped tests should drop; the spec files that still skip are listed in `docs/testing/e2e_test_data_requirements.md` ("Not covered by the refresh").
3. Post both numbers on the refresh task. Only then announce "staging is open again".

## Logic & formulas
Per-table allowance of the row-count check: `max(25, 0.5 % of production rows)`; staging rows of fixture transport boxes are not counted. See the tool page.

## Configuration
| Key | Repo default | Meaning |
|---|---|---|
| `PROD_DB_READONLY_CONNECTION_STRING` | Key Vault `PROD-DB-READONLY-CONNECTION-STRING` | production read-only role (db, verify) |
| `STAGING_DB_CONNECTION_STRING` | Key Vault `STAGING-DB-CONNECTION-STRING` | staging `Heblo_TST` (db, fixtures, verify) |
| `SHOPTET_TEST_API_TOKEN` | Key Vault `SHOPTET-TEST-API-TOKEN` | token of test store 780175 (shoptet; optional for verify: if the secret is missing the mock-order row is SKIPPED) | |
| `STAGING_API_BEARER_TOKEN` or `E2E_CLIENT_ID` + `E2E_CLIENT_SECRET` + `AZURE_TENANT_ID` | none | staging API smoke calls in verify |

## Runtime facts
- Database copy: first real run done 2026-12-22 (issue #4738). Fixtures and the Shoptet step are merged (#4739, #4740) and need their first approved real run; the first run of Step 3 must also confirm order back-dating (tool page).
- The Abra restore (Step 1) has not been run by this runbook yet; the Flexi menu names above are unverified until its first run.

## Known quirks
- **Failure and re-run.** A failing step does not need the earlier ones repeated. `db` is one transaction (a failure rolls back, staging keeps its old data); `fixtures` is one transaction and idempotent; `shoptet` replaces its own batch (a half-finished run is repaired by running it again); `verify` can be repeated any time. If Step 1 fails or is unsure, stop: the later steps read the Abra product codes. If the restore replaced the test company with wrong data, restore again from the backup. Nothing here can damage production: the production side is read-only.
- **Not refreshed on purpose:** analytics mirrors (`flexi_raw`, `shoptet_raw`, `ga4_agg`), the catalog feed (staging still reads `www.anela.cz/heureka/export/products.xml`), blob storage (photobank, documents, files), users and permissions (`staging_owned`), and all personal data (replaced by fictitious fixtures).
- `MAS001001M` (batch planning) comes from the Abra catalog, so it exists in staging only after Step 1.
- Concurrent writes: the live staging app and production keep writing during the copy, which is why verify has an allowance.

## Code entry points
- `scripts/staging-refresh/run-local.py` — launcher (`--steps all|db|fixtures|shoptet|verify`)
- `scripts/staging-refresh/verify.py` — read-only verification and summary
- `scripts/staging-refresh/tables.yml` — table classification
- `.github/workflows/staging-data-refresh.yml` — `checks` job only
- `docs/development/staging-data-refresh.md` — tool details
