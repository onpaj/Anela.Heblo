# Staging refresh: local launcher, workflow trimmed (#4756, ANE-433)

Builds on `2026-12-21-staging-refresh-local-run.md` (ANE-412). Changes versus it: the DB copy leaves the workflow (only `checks` stays) and `run-local.py` is added.

Goal: the DB copy runs only as a local script (`run-local.py`) on a host whose IP is allowed in the production DB firewall; the GitHub workflow keeps only `checks`.

Builds on main (`refresh.py` already reads `PROD_DB_READONLY_CONNECTION_STRING` / `STAGING_DB_CONNECTION_STRING` from env and enforces guards in `assert_safety`).

1. Tests first (`test_launcher.py`, pure, no Postgres): dry-run is the default; `--write` is the only way to a real run; `--dry-run` and `--write` are mutually exclusive; `--steps` accepts all|db; Key Vault resolution uses secret names only, never puts values in argv, and error/`--help` output contains no values; guard tests with fake connections (target must be `Heblo_TST`, source must differ and not be it).
2. `run-local.py`: argparse, env vars first, optional `az keyvault secret show` by secret name (value read from stdout, passed on only through the environment), then calls `refresh.main`.
3. Remove `db-copy`, `workflow_dispatch`, the `staging-data-refresh` environment from the workflow; keep `checks`.
4. Runbook: local run, secret names, dry-run first, execution gate (IT-InfraAdmin runs it only after Ondra's explicit per-run approval stating the environment).
Decision: no `.env` loading; `--steps all` equals `db` until fixtures/shoptet/verify (#4739-#4741) land.
