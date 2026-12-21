# Staging data refresh: workflow + DB copy (#4738) — plan

Issue: onpaj/Anela.Heblo#4738. Paperclip task ANE-378.

## Decisions (recorded where the spec left room)
- Implementation is Python (`scripts/staging-refresh/refresh.py`, psycopg 3 + PyYAML) run from GitHub Actions; Python is already used in repo tooling and COPY streaming between two servers needs no extra infra.
- `tables.yml` lists every table explicitly (reviewable); only `OpenIddict*` is a prefix pattern (not in the EF model). Spec wildcards (`Smartsupp*`, `Overtime*`, `PackingMaterial*`, `Ad*`...) were expanded against the EF model snapshot.
- Tables not named in the spec were classified from their columns: copy = `Lots`, `GiftSettings`, `LeafletChunks` (FK to `LeafletDocuments`); personal = `Journal*` (free text), `MindMap*` (from transcripts), `BankImportStates`, `DeletedPlaudRecordings` (e-mails), `LeafletGenerations` (user ids, feedback); ignore = `Articles*`, `ImportedMarketingTransactions`, `PricingScenario*`, `PrinterMediaStates`, `ProductRecommendations`.
- `TRUNCATE` without `CASCADE` (a hidden FK would otherwise wipe other tables); abort instead.
- Staging secret name `STAGING_DB_CONNECTION_STRING` (no existing GitHub secret was found in the workflows; to be created next to `PROD_DB_READONLY_CONNECTION_STRING`).
- Dry run opens the target session read-only, so it cannot write.

## Tasks
1. `tables.yml` + test that every EF-model table is classified (done).
2. `refresh.py`: guards, plan, copy, verify (done).
3. Tests incl. real Postgres (dry run no write, copy, unknown table, wrong target, writable source, type mismatch) (done).
4. Workflow `staging-data-refresh.yml` with `checks` job + `db-copy` job, extensible (done).
5. Docs `docs/development/staging-data-refresh.md` (done).

## Not verifiable before merge
Real run against production/staging: needs `PROD_DB_READONLY_CONNECTION_STRING` and `STAGING_DB_CONNECTION_STRING` and network reachability of both servers from the runner.

## Fix loop 1 (Thufir, head 62334e2)
- Person / free-text columns of copy tables are masked (`mask`) or explicitly `reviewed` in tables.yml; test + runtime guard.
- `pull_request` trigger (paths filter) runs only `checks`.
- Table listing from `pg_class` (limited-role test).
- All-or-nothing: a real run with plan problems raises before TRUNCATE.
- `db-copy` bound to environment `staging-data-refresh` (IT-InfraAdmin creates it).
- TLS verify-full by default; plaintext modes rejected.
- Verification moved before commit.
