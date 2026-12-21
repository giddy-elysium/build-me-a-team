# CLAUDE.md

@AGENTS.md

AGENTS.md is the shared source of instructions. This file adds only what is specific to Claude Code.

- Load `PROJECT_VISION.md`, the wiki and `docs/` only when the task needs them, not at the start of every session.
- Delegate wide searches to a subagent and keep its conclusion, not the files it read. Run independent slices in parallel only in separate worktrees, then merge them one at a time.
- Project skills go in `.claude/skills/<name>/SKILL.md` and should be used when one fits the task. Add a skill when a workflow repeats, not before.
- Keep auto-memory for the owner's preferences and decisions. Facts that belong to the repository go here or in AGENTS.md.
