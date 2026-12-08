# Vendored superpowers skills

These skill folders are copied unchanged from [obra/superpowers](https://github.com/obra/superpowers):

- Tag: `v7.0.2`
- Commit: `22f0b463e7a5e579904dd6211a520321035526f7`
- License: MIT, Copyright (c) 2025 Jesse Vincent. Full text in [`SUPERPOWERS-LICENSE`](SUPERPOWERS-LICENSE).

They are checked in so Claude runs without the superpowers plugin (ProPR coding agents,
cloud sessions) still get them through native `.claude/skills/` discovery. How the
agents should use them is in the root `CLAUDE.md` ("Implementing issues").

| Skill | Used for |
|-|-|
| `writing-plans` | write the implementation plan |
| `subagent-driven-development` | execute the plan (default) |
| `executing-plans` | execute the plan inline (no subagent tool) |
| `test-driven-development` | standing rule |
| `systematic-debugging` | standing rule |
| `verification-before-completion` | standing rule |
| `requesting-code-review` | review during plan execution |
| `receiving-code-review` | handling PR review comments |
| `brainstorming` | interactive only, not in unattended runs |
| `using-superpowers` | interactive only |
| `using-git-worktrees` | interactive only; ProPR/AgentHarness own worktrees |
| `finishing-a-development-branch` | interactive only; ProPR/AgentHarness own commits and PRs |
| `dispatching-parallel-agents` | optional |
| `writing-skills` | interactive only |

`diagnosing-superpowers` is deliberately not vendored.

Do not edit files inside these folders. Repo-specific behaviour belongs in `CLAUDE.md`,
so an update stays a plain copy.

## Updating

```bash
TAG=v7.0.3   # the new tag
SKILLS="writing-plans subagent-driven-development executing-plans test-driven-development \
  systematic-debugging verification-before-completion requesting-code-review receiving-code-review \
  brainstorming using-superpowers using-git-worktrees finishing-a-development-branch \
  dispatching-parallel-agents writing-skills"
TMP=$(mktemp -d)
git clone -q --depth 1 --branch "$TAG" https://github.com/obra/superpowers.git "$TMP/sp"
git -C "$TMP/sp" rev-parse HEAD   # put this commit in the list above
for s in $SKILLS; do rm -rf ".claude/skills/$s"; cp -Rp "$TMP/sp/skills/$s" ".claude/skills/$s"; done
cp "$TMP/sp/LICENSE" .claude/skills/SUPERPOWERS-LICENSE
```

Then update the tag and commit above, read the upstream `RELEASE-NOTES.md`, and check
that the "Implementing issues" section of `CLAUDE.md` still matches the skills (the
execution-handoff question in `writing-plans`, the worktree/finishing steps in
`subagent-driven-development` and `executing-plans`, the plan path).

Local sessions with the superpowers plugin enabled (`.claude/settings.json` enables it)
see each skill twice: `superpowers:<name>` from the plugin and `<name>` from this folder.
