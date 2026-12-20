# CLAUDE.md

Guidance for Claude Code working in this repository.

## Project

**Anela Heblo** — cosmetics company workspace, Clean Architecture monorepo (.NET 8 + React).
MediatR + MVC controllers, Vertical Slice organization, single Docker image, Azure Web App for Containers.

## Documentation map

Read the relevant doc **before** implementation work touches that area. No architectural changes without consulting these first — when in doubt, ask.

**Architecture**
- `docs/architecture/📘 Architecture Documentation – MVP Work.md` — modules, data flow, business logic
- `docs/architecture/filesystem.md` — directory layout, component placement, naming conventions
- `docs/architecture/development_guidelines.md` — DTO/contract rules, module boundaries, persistence
- `docs/architecture/infrastructure.md` — deployment, CI/CD, Docker
- `docs/architecture/environments.md` — port mappings, CORS, Azure config
- `docs/architecture/testing-strategy.md` — BE/FE/E2E testing approach
- `docs/architecture/metabase.md` — where reporting lives, `metabase_ro` grant model, `flexi_raw` ops (read before touching a reporting schema or a Metabase grant)

**Development**
- `docs/development/setup.md` — commands, auth setup, Docker, code formatting
- `docs/development/api-client-generation.md` — OpenAPI client generation (C# + TypeScript)
- `docs/development/feature-flags.md` — read before adding or checking a feature flag

**Design**
- `docs/design/ui_design_document.md` — design system, colors, typography, components
- `docs/design/layout_definition.md` — page layout standards (read before any UI work)

**Testing**
- `docs/testing/playwright-e2e-testing.md` — E2E setup, authentication, commands
- `docs/testing/test-data-fixtures.md` — available test data for E2E tests
- `docs/testing/e2e-module-guide.md` — module boundaries for parallel E2E execution
- `docs/testing/reportportal.md` — ReportPortal reporting for BE/FE/E2E (opt-in via `RP_ENABLE`)

**Integrations**
- `docs/integrations/mcp-server.md` — MCP tools, endpoints, client config (49 tools)
- `docs/integrations/shoptet-api.md` — Shoptet REST API findings

**Processes** — `docs/processes/INDEX.md` indexes agent-facing docs for every sync, calculation and data feed (where data comes from, how it's computed). Read the relevant one before changing a process.

**Features** — `docs/features/` has per-feature specs.

## Coding behavior

**Think before coding.** State assumptions explicitly before starting. If multiple interpretations exist, present them — don't pick silently. If something is unclear, stop, name what's confusing, and ask. Push back when a simpler approach exists.

**Surgical changes.** Touch only what the task requires. Don't improve adjacent code, comments, or formatting. Match existing style even if you'd do it differently. If you notice unrelated dead code, mention it — don't delete it. Every changed line should trace directly to the request.

**Goal-driven execution.** For multi-step tasks, state a brief plan with a verifiable check per step before writing code. Strong success criteria let you loop independently; weak criteria require constant clarification.

## Implementing issues

The superpowers skills are vendored in `.claude/skills/` (see `.claude/skills/SUPERPOWERS.md`). A skill that says `superpowers:<name>` means the `<name>` skill there, or the plugin's copy if both are loaded.

- **Plan, then execute.** When implementing an issue, first use `writing-plans` to write the plan, then execute it with `subagent-driven-development`. Fall back to `executing-plans` only when no subagent tool is available.
- **Plans go to `docs/superpowers/plans/YYYY-MM-DD-<feature-name>.md`** (the existing convention and the `writing-plans` default). Commit the plan with the change.
- **Unattended runs** (ProPR coding agents, or any run where no human answers): the issue is the spec, so skip `brainstorming`. Don't ask questions or wait for review. When `writing-plans` asks which execution approach to use, don't ask: pick subagent-driven. Where "Think before coding" says to stop and ask, make the call and record it (plan, ledger, PR description) instead.
- **No git plumbing of your own.** Work in the current branch and worktree. Skip the steps that use `using-git-worktrees` or `finishing-a-development-branch`; ProPR (or the AgentHarness pipeline) pushes and opens the PR. Local commits on the current branch are fine (the per-task reviews diff them), but don't create branches, worktrees or PRs, and don't push.
- **Standing rules for every change:** `test-driven-development`, `systematic-debugging` for any bug or failing test, `verification-before-completion` before claiming done (together with "Validation before completion" below), and `receiving-code-review` when fixing PR review comments.

## Project-specific rules

These encode **project-specific** gotchas not covered by the global rules in `~/.claude/rules/`.

- **DTOs are classes, never C# records.** OpenAPI client generators mishandle record parameter order. Internal domain types may still be records. (See `docs/architecture/development_guidelines.md`.)
- **API hooks use absolute URLs.** Construct as `${apiClient.baseUrl}${relativeUrl}` — relative URLs hit port 3001 instead of 5001. (See `docs/development/api-client-generation.md`.)
- **E2E tests auth via `navigateToApp()`.** Using `createE2EAuthSession()` alone skips the frontend session and triggers the Entra ID login screen. (See `docs/testing/playwright-e2e-testing.md`.)
- **E2E tests use fixtures from `frontend/test/e2e/fixtures/test-data.ts`.** Throw (don't skip) when expected data is missing. (See `docs/testing/test-data-fixtures.md`.)
- **E2E tests live in their module folder** under `frontend/test/e2e/<module>/`. (See `docs/testing/e2e-module-guide.md`.)
- **Shoptet API findings must be documented before use.** No sandbox — every call hits a live store. Write new endpoints, status values, and quirks to `docs/integrations/shoptet-api.md` before relying on them.
- **All secrets go to Azure Key Vault, never to Web App environment variables.** Staging: `kv-heblo-stg`. KV secrets use `--` as separator (e.g. `ConnectionStrings--Staging`, `HomeAssistant--BaseUrl`). The app reads `KeyVault:Uri` from App Settings and loads all secrets from KV at startup. Do not add or update secrets in Azure Portal App Settings — use `az keyvault secret set --vault-name kv-heblo-stg --name "..." --value "..."` instead.
- **Process changes update their process doc in the same PR.** Adding or changing a sync, calculation, data feed, scheduled job or side-effecting user workflow means creating/updating its `docs/processes/` doc (template: `_TEMPLATE.md`; each module also has a `module-<slug>.md` overview, template `_TEMPLATE_MODULE.md`) and running `python3 scripts/process-docs/check.py index`. If behaviour didn't change, bump `verified_at`. Staleness is measured from the later of `verified_at` and the doc's own last commit, so editing the doc in the same PR as the code is enough — you don't need to know the eventual squash-merge SHA. Runtime facts found while debugging go into the doc's *Runtime facts* / *Known quirks*, not only into agent memory. CI fails (and comments) when a PR touches owned code without its doc. The 📚 Process Docs job gates the test jobs, so nothing else runs until it passes. The pipeline skills (`implement-next-task`, `automerge-pr`, `rework-pr`) must treat that CI failure as part of the change and resolve it in the same PR.

## Validation before completion

Before declaring any task done:

- BE: `dotnet build` + `dotnet format`
- FE: `npm run build` + `npm run lint`
- All tests touched by the change must pass
- Running BE tests in an agent container (ProPR, CI-like sandboxes): the first build is slow (10+ min) and a foreground command times out at 10 min.
  Build first (`dotnet build backend/test/Anela.Heblo.Tests`), then run only the relevant tests with
  `dotnet test backend/test/Anela.Heblo.Tests --no-build --filter "FullyQualifiedName~<Class>"`.
  If a run must go to the background, check its log every few minutes; never wait silently for a long time,
  because ProPR stops agents that produce no output for 30 min. Don't run the whole suite unless the change needs it.
- E2E: `./scripts/run-playwright-tests.sh` against staging
- Deploying a PR build to staging (Developer, before every Tester handover) and checking which SHA is on staging: `docs/development/staging-pr-deploy.md`

## Project facts

- Solo developer + AI-assisted PR review.
- Database migrations are manual (not automated in deployment).
- OpenAPI TypeScript client is auto-generated on build.
- Docker images are pushed to Docker Hub.
- E2E suite runs **nightly**, not in PR CI.
- **GitHub access depends on who is asking.** Interactive/manual work (you, answering a
  question or driving a task by hand) uses the `gh` CLI. The pipeline skills
  (`/automerge-pr`, `/automerge-all`, `/hygiene-pr`, `/hygiene-all`, `/rework-pr`,
  `/rework-all`) use the `github` MCP server (`mcp__github__*`) for their own reads and
  writes, falling back to `.claude/skills/_lib/gh_api.sh` (curl+REST, `USE_GH_API=1`)
  when MCP is not connected — they run where `gh` is blocked. Never use the
  `mcp__plugin_everything-claude-code_github__*` plugin tools in either mode.

## Memory

Cross-session knowledge lives in `memory/`. Read relevant files at session start; write learnings during the session.

- `memory/decisions/` — architectural and library choices with reasoning
- `memory/patterns/` — confirmed implementation patterns for this codebase
- `memory/gotchas/` — bugs, edge cases, hard-won lessons
- `memory/context/state.md` — current branch, in-flight work, blockers (update at session end)
