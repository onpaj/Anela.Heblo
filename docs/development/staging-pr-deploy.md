# Deploying a PR build to staging

Every Heblo PR is deployed to staging by the **Developer** before it is handed to the
Tester. This page is the runbook. Staging only — production deploys stay with Ondra.

| | |
|---|---|
| Staging URL | `https://heblo.stg.anela.cz` (Azure Web App `heblo-test`, resource group `rgHeblo`) |
| Staging DB | `Heblo_TST` (production is `Heblo_V3` — never touch it) |
| Shoptet used by staging | STG shop `780175.myshoptet.com` (never `www.anela.cz`) |
| Workflow | `.github/workflows/deploy-staging-manual.yml` ("🚀 Deploy to Staging (Manual)") |

Staging is **one shared slot**: a deploy replaces whatever PR was there. Check what is on staging
first (step 4) and say in the PR/task which PR you are replacing if a retest is still running.

## 1. Wait for the PR image

`ci-feature-branch.yml` builds and pushes the image on every push to an open PR. Wait until the
job **🐳 Build & Push Docker Image** on the PR's latest commit is green:

```bash
gh pr checks <PR> --watch
```

The image tag is `staging-PR<PR>-<first 7 chars of the PR head SHA>`, e.g. `staging-PR4724-43aae0c`.
A deploy started before that job finishes fails in the step **Verify image exists on Docker Hub** because the tag does not exist yet. The same failure means CI never published the tag for that head SHA (CI did not run on it, failed, or the build job was skipped): push a commit or re-run CI.

## 2. Trigger the deploy

```bash
gh workflow run deploy-staging-manual.yml -R onpaj/Anela.Heblo -f pr_number=<PR>
```

(Alternative: `-f branch_name=<branch>` — use only one of the two inputs.)
The workflow resolves the PR head SHA, points `heblo-test` at the image, restarts it, waits until `/health/ready` returns 200 **and** `/api/configuration` reports the expected version (the run fails otherwise) and comments the deployed version on the PR.

## 3. Wait for it to finish

```bash
RUN_ID=$(gh run list -R onpaj/Anela.Heblo --workflow deploy-staging-manual.yml -L 1 --json databaseId -q '.[0].databaseId')
gh run watch "$RUN_ID" -R onpaj/Anela.Heblo --exit-status
```

## 4. Confirm which SHA is on staging

```bash
curl -s https://heblo.stg.anela.cz/api/configuration
# {"version":"staging-PR4724-43aae0c","environment":"Staging",...}
gh pr view <PR> -R onpaj/Anela.Heblo --json headRefOid -q '.headRefOid[0:7]'
```

The `version` field is the `APP_VERSION` app setting written by the deploy. The 7-char SHA in it
must equal the PR head SHA. If the PR got new commits after the deploy, deploy again before
testing. `/health` returning `Healthy` or `Degraded` means the app is up; `Degraded` comes from
an optional dependency and does not block a retest by itself.

## 5. Hand over to the Tester

Create exactly **one** verification task for the Tester per PR (reuse it for retests) and include:
PR number, deployed `version` string from step 4, what to verify, and any staging data or
permission setup the test needs.

## Staging permissions and test data

The Developer and the Tester may change staging through its API and the `Heblo_TST` database
(Ondra's decision, 2026-12-16), e.g. to grant a new permission to a group. Grants live in
`public."PermissionGroups"` / `public."GroupPermissions"`; see the SQL in
`docs/integrations/marketing-agents-identity.md` section 3. SQL grants take effect within
5 minutes (permission cache). Never run such SQL against production, and never use
`scripts/seed-authorization.sh --reset-group` (it wipes hand-made grants).
