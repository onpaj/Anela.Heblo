---
name: github-storage
description: Retired. The AgentHarness GitHub queue backend (queue:*, state:*, feat:* issue labels) is no longer used in this repository. Do not use this skill and do not create those labels.
---

# Retired

This repository no longer uses the AgentHarness GitHub queue backend. Its
issue labels (`queue:*`, `state:*`, `feat:*`, `harness:*`,
`agentharness-feature`, `implement`, `agent-subtask`, `claimed-by:*`) were
deleted on 2026-12-21 during a label cleanup.

Do not recreate those labels. Work is picked up through the `agent` label
pipeline (`plan-next-task`, `implement-next-task`, `groom`).

This file is a deliberate local edit rather than a deletion: `agentharness init`
reinstalls missing scaffolding files but keeps files changed since the last
`init`, so the stub stops the old skill from coming back.
