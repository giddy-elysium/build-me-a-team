---
name: debugging
description: Find and fix a Clubhouse bug, failing test, determinism break, save that won't load or journal that won't replay. Use when something behaves wrongly or a check fails.
---

# Debugging

## When to use

- A failing test or CI check, a crash, wrong numbers on a screen, a world hash mismatch, a save or journal problem.

## Workflow

1. **Reproduce with the smallest run.**
   - One test: `dotnet test tests/Clubhouse.Tests --filter "FullyQualifiedName~<Class>"` or `--filter "DisplayName~AC-26"`.
   - Simulation: `dotnet run --project src/Clubhouse.Headless -- simulate --seed 1 --seasons 2` prints the world hash; run it twice to check determinism.
   - Saves and journals: `-- load --save FILE` checks a save's hash; `-- replay --save FILE --journal FILE [--until yyyy-MM-dd]` replays a career.
   - Build warnings: `dotnet build -c Release -warnaserror` (CI fails on any warning).
2. **Narrow it down.** Bisect by date with `--until`, by seed, or with `git log`/`git bisect` on the branch. Use [docs/PROJECT_MAP.md](../../../docs/PROJECT_MAP.md) to go straight to the area.
3. **Common causes here:**
   - Hash mismatch: new state missing from `WorldHash.Compute` or the save; randomness not through `Rng.For`; ordering that depends on a dictionary or a thread.
   - Old save fails: missing or unguarded migration step.
   - Journal fails: a renamed command or field, or a new field written when default.
   - Headless view test can't find a control: name scope; look it up through its named parent.
   - A payment applied twice: a `Ledger.Run` key that isn't stable.
4. **Fix the cause, not the symptom,** and add a test that failed before the fix.
5. Known flaky under load: "AC-26 Autosaves rotate" and "S3b Out of work". Re-run alone before chasing them.

## Outcome

The root cause named, a fix, a regression test, and the command output that shows it passing.
