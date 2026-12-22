# Plan: staging refresh, Shoptet mock order batch (#4740)

Spec: https://github.com/onpaj/Anela.Heblo/issues/4740. Adapted to the current structure: the refresh is a local script
(`scripts/staging-refresh/run-local.py`, PR #4801 fixtures step); the workflow has only the `checks` job.

Decisions
1. New module `shoptet_orders.py` (stdlib only, no new dependency) and launcher step `--steps shoptet`; **not** part of `all` (external write).
2. Dry run is the default; `--write` needed. Hard guard: `GET /api/eshop` -> `eshopId == 780175` before any other call; API host constant.
3. Back-dating: OpenAPI documents `creationTime` on `POST /api/orders`; not exercised live (no write by IT-Dev). The first approved run prints a check; fallback documented.
4. Production weights and Abra codes are input files (no DB/ERP access from this step); only quantities per code.
5. Previous batch = e-mail `mock+<digits>@example.com` AND remark marker (both), so real orders cannot be matched.
6. Order list has no `externalCode`, hence e-mail+remark for cleanup; `externalCode` is still set (required by the API) as `MOCK-STG-NNNNNN`.

Steps (TDD, fake client, no network)
1. Tests: store guard, dry run writes nothing, only marked orders deleted, delete before create, exact count, fictitious data and marker, back-dated times, code intersection and skipped list, status mix, token never printed, launcher wiring.
2. Implement `shoptet_orders.py`, launcher step.
3. Docs: `docs/development/staging-data-refresh.md`; CI runs the new tests (`staging-data-refresh.yml` `checks`).

## Fix after IT-Tester FAIL (ANE-556)

`find_previous_batch` read the marker from the list item's `remark` (customer remark), but the batch writes it to `notes.eshopRemark`, which the order list never returns. Fix: pick candidates by `mock+<digits>@example.com` in the list, then confirm the marker in `notes.eshopRemark` via `GET /api/orders/{code}?include=notes`. Test fakes now mirror the real shape (list without marker, detail with it).
