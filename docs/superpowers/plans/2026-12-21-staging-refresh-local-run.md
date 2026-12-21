# Staging refresh: local run (ANE-412)

Goal: `scripts/staging-refresh/refresh.py` runs from a company machine (egress IP allowed in the production PostgreSQL firewall); the GitHub-hosted runner cannot reach production.

1. Test first: `read_connection_strings` names missing variables, never values (`test_refresh.py`).
2. Implement `read_connection_strings` in `refresh.py`; `main` uses it. Variable names unchanged (`PROD_DB_READONLY_CONNECTION_STRING`, `STAGING_DB_CONNECTION_STRING`); dry-run and all safety checks untouched.
3. Docs: section "Local run" in `docs/development/staging-data-refresh.md` (python3 + psycopg/pyyaml; psql not required), workflow status note.
4. Workflow file unchanged; `checks` job still works.
Decision: no `.env` file loading, to avoid secrets on disk.

Superseded in part by `2026-12-21-staging-refresh-local-launcher.md` (#4756): the workflow is no longer unchanged (db-copy removed) and `run-local.py` is the launcher.
