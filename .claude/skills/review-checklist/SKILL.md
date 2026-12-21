---
name: review-checklist
description: Checklist for reviewing a Clubhouse change before commit or pull request for the risks this project cares about (determinism, saves, journals, computer-run clubs, idempotent payments, scale). Use when asked to review a diff, a branch or a slice, or before opening a pull request.
---

# Review checklist

## When to use

- Before a commit of a slice, before a pull request, or when asked to review.
- Alongside the built-in `/code-review`, which hunts for bugs in general: this list adds the risks particular to Clubhouse.

## Workflow

1. **Read the diff, not the repo:** `git diff main...HEAD --stat`, then only the files that matter. Read surrounding code only where a finding needs it.
2. **Check the hard-to-reverse foundations** (AGENTS.md, *Changes that are expensive to undo*):
   - **Determinism:** randomness goes through `Rng.For`; no `DateTime.Now`, unordered dictionary iteration or parallel order in results. New state is in `WorldHash.Compute`.
   - **Saves:** schema change → `SaveSchema.Version` bump + guarded step in `Data/Migrations.cs`; golden saves in `tests/golden` still load.
   - **Journals:** new commands have a `[JsonDerivedType]` name; new optional fields are ignored when default, so old journals replay.
   - **Computer-run clubs:** same Core functions as the player; new options default to old behaviour.
   - **Payments:** through `Ledger.Run` with a stable key, so running twice changes nothing.
3. **Check the rest:**
   - Scale: the world is meant to grow large, so watch for per-day work over every player or club.
   - Reuse instead of a parallel version; no abstraction without a second use.
   - UI: no decorative buttons, no demo data, generated theme files untouched.
   - Tests from the [CONTRIBUTING table](../../../docs/CONTRIBUTING.md#tests); CHANGELOG for player-visible changes; commit prefix.
4. **Report findings** most severe first, each with the file, line and a concrete failure case. Say what you didn't check.

## Outcome

A short list of verified findings, or a plain statement that none were found and what was covered.
