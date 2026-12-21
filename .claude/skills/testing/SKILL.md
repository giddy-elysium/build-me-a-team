---
name: testing
description: Choose, write and run the right Clubhouse tests for a change. Use when adding tests, deciding what to run, or verifying before a commit or pull request.
---

# Testing

## When to use
- After a change, to decide which tests it needs and which checks to run.
- When writing new tests.

## Workflow
1. **Pick the tests the change needs** from the table in [docs/CONTRIBUTING.md](../../../docs/CONTRIBUTING.md#tests). Use the wiki's AC IDs in display names (`AC-134 …`).
2. **Use the existing helpers** in `tests/Clubhouse.Tests`: `TestWorlds` for a world, `AppTests.NewCareer` for a career, `WorldComparer` for world differences. New player commands go into `SessionTests.AllCommands`.
3. **Run the narrowest set first:**
   ```bash
   dotnet build -c Release
   dotnet test --no-build -c Release tests/Clubhouse.Tests --filter "FullyQualifiedName~ProjectLifecycleTests"
   dotnet test --no-build -c Release tests/Clubhouse.Tests --filter "DisplayName~AC-134"
   dotnet test --no-build -c Release tests/Clubhouse.Desktop.Tests --filter "FullyQualifiedName~ViewTests"
   ```
4. **Before a pull request, run everything** in AGENTS.md, *Verifying*: build with `-warnaserror`, both test projects, `dotnet format --verify-no-changes`, and the 20-season benchmark. CI also needs Core and Data coverage of 90% lines and 85% branches.
5. **Special cases:**
   - Save change: the AC-24 round trip with the new state non-default; old saves in `tests/golden` must load.
   - Design system: `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests` regenerates the theme, then commit the JSON and generated files together.
6. **Ask before running** builds and tests if the owner has said to run them only on request.

## Outcome
Tests that cover the change, and results reported exactly as they ran: passed, failed, flaky or not run.
