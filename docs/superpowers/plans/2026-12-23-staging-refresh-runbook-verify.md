# Staging refresh: runbook, manual Abra restore, verification (issue #4741)

Goal: tie the staging refresh into one repeatable process. Spec: https://github.com/onpaj/Anela.Heblo/issues/4741.

## Decisions (adaptations of the spec)
- The refresh runs only as a local script (#4756); `staging-data-refresh.yml` has only the `checks` job and no secrets, and GitHub runners cannot reach production. So `verify` is a local step `run-local.py --steps verify` (`scripts/staging-refresh/verify.py`), not a workflow job. The workflow `checks` job runs its unit tests. No `db-copy` job or `workflow_dispatch` is re-added.
- The "job summary" is the Markdown summary the step prints (and `--summary-file` writes); it is posted on the refresh task.
- "Rows created during the run" cannot be known, so the row-count allowance is `max(25, 0.5 % of production)`, configurable. Fixture transport boxes are excluded on the staging side.
- Runbook is `docs/processes/flow-staging-data-refresh.md`: `check.py` requires the `flow-` prefix for the workflow kind (the spec names `staging-data-refresh.md`).
- Verify is read-only: both DB sessions read-only, Shoptet GET only, `--write` rejected, never part of `--steps all`.
- Every write step (db, fixtures, shoptet) keeps Ondra's per-run approval naming the environment.

## Tasks
1. TDD `verify.py`: row counts, fixture presence, mock orders, API smoke, summary (`test_verify.py`).
2. Launcher: `--steps verify`; tests in `test_launcher.py`.
3. Runbook, INDEX (`check.py index`), tool page section, E2E data requirements coverage table.
4. Add `test_verify.py` to the workflow `checks` job.

## Validation
`python -m unittest` over the five test files; `python3 scripts/process-docs/check.py check`. No run against staging, production or Shoptet.
