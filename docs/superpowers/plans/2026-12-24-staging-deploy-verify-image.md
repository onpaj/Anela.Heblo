# Staging deploy must fail when the image is missing (ANE-671)

Root cause: `deploy-staging-manual.yml` pointed `heblo-test` at `staging-PR<n>-<sha>` without checking that
the tag exists, and its readiness loop never failed (it only `break`s on success). For PR #4819 no CI run
existed for head `5bda05d`, so `Build & Push Docker Image` never published the tag, yet run 51446716418 was green.

Changes:
1. New step "Verify image exists on Docker Hub" (`docker manifest inspect`) before Azure login/deploy.
2. Readiness step now requires `/health/ready` = 200 and `/api/configuration` version = expected tag, else `exit 1`.
3. Runbook `docs/development/staging-pr-deploy.md` updated.

Validation: YAML parses; behaviour is verified by running the workflow on this PR's branch (missing tag must fail).
