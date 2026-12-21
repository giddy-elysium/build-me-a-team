---
name: testing
description: Choose, write and run the right Clubhouse tests and checks for a change. Use when adding tests, deciding what to run, or verifying before a commit or pull request.
---

# Testing

## When to use

- After a change, to decide which tests it needs and which checks to run.
- When writing new tests.

## Workflow

1. **Pick the tests the change needs** from the table in [docs/CONTRIBUTING.md](../../../docs/CONTRIBUTING.md#tests). Use the wiki's AC IDs in display names (`AC-134 …`).
2. **Use the existing helpers** in `tests/Clubhouse.Tests`: `TestWorlds` for a world, `AppTests.NewCareer` for a career, `AppTests.Idle` to wait for the shell, `WorldComparer` for world differences. New player commands go into `SessionTests.AllCommands`. Tests are async when they wait on tasks; never block on `.GetResult()` (xUnit1031 fails the build).
3. **Choose how much to run** from the risk table in [docs/QUALITY_CHECKS.md](../../../docs/QUALITY_CHECKS.md#how-much-to-run). While working, run the narrowest set:

   ```bash
   dotnet build -c Release
   dotnet test --no-build -c Release tests/Clubhouse.Tests --filter "FullyQualifiedName~ProjectLifecycleTests"
   dotnet test --no-build -c Release tests/Clubhouse.Tests --filter "DisplayName~AC-134"
   dotnet test --no-build -c Release tests/Clubhouse.Desktop.Tests --filter "FullyQualifiedName~ViewTests"
   ```

   Build once, then use `--no-build`. Don't re-run a check when nothing it covers has changed since it passed.
4. **Before a pull request, run everything** in the quality checks table, as CI does.
5. **Special cases:**
   - Save change: the AC-24 round trip with the new state non-default; old saves in `tests/golden` must load.
   - Design system: `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests` regenerates the theme. Commit the JSON and the generated files together.
   - Incremental builds can hide analyzer errors: after changing analyzer settings, build with `--no-incremental`.
6. **Pre-existing failures:** if a test fails without your change (check with `git stash`, or against the base commit), say so and keep it separate from your results. The known ones are listed in QUALITY_CHECKS.
7. **Ask before running** builds and tests if the owner has said to run them only on request.

## Reporting

Report exactly what ran and its result: the command, passed and failed counts, and the names of any failures. "Not run" is a valid result. Never report a check as passing unless it ran and passed here.

## Outcome

Tests that cover the change, and verification matched to its risk, reported as it actually happened.
