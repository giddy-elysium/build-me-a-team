# Quality checks

What checks Clubhouse, when, and how to run it yourself. Which tests a change must add is in [CONTRIBUTING](CONTRIBUTING.md#tests); this page is about running checks.

## The checks

| Check | Run it locally | Runs automatically |
|---|---|---|
| Formatting and code style | `dotnet format --verify-no-changes` | CI; the Claude Code hook formats each edited `.cs` file |
| Build, with every compiler and analyzer warning as an error (includes unused usings, IDE0005) | `dotnet build -c Release -warnaserror` | CI |
| Tests: Core, Data and view-models (`Clubhouse.Tests`), headless views (`Clubhouse.Desktop.Tests`) | `dotnet test -c Release` | CI |
| Coverage of Core, Data and App: at least 90% lines, 85% branches | `dotnet test -c Release tests/Clubhouse.Tests --collect:"XPlat Code Coverage"` | CI |
| Determinism: same seed, same world hash | `dotnet run -c Release --project src/Clubhouse.Headless -- simulate --seasons 3 --seed 42` twice; compare the hash | CI |
| Saves: play a season on disk, replay its journal, load a save | the `career`, `replay` and `load` commands in the headless runner (see `ci.yml`) | CI |
| Balance: twenty seasons end with `Plausibility: PASS` and `Save size: PASS` | `dotnet run -c Release --project src/Clubhouse.Headless -- benchmark --seasons 20 --seed 1` | CI |
| Known vulnerable or deprecated packages | `dotnet list package --vulnerable --include-transitive`, `dotnet list package --deprecated` | CI: high or critical fails, the rest warns |
| Code scanning (C# and workflows) | not local | `security.yml`: on changes and weekly; results under Security, Code scanning |
| New dependencies on a pull request | not local | `security.yml`: dependency review, fails on high severity |
| Pull request title prefix | not local | `pr-title.yml` |
| Secrets pushed by mistake | not local | GitHub secret scanning with push protection (repository setting) |

`build` (in `ci.yml`) and `check` (in `pr-title.yml`) are required to merge into `main`. When only documentation changed (Markdown, `docs/` other than `docs/design-system`, the licence, issue templates, agent skills), `build` still runs and passes but skips the build and tests.

## How much to run

Match the checks to the risk of the change. If you aren't sure which tier a change is in, use the higher one. A tier is never a reason to skip a test the change needs.

| Risk | Examples | Run |
|---|---|---|
| Low | Docs, text, comments, a style tweak with no logic | Nothing for docs. For a XAML or style tweak: build, and `ViewTests` |
| Medium | A feature, a rule, a view-model, a screen | Build; the tests for the area (`--filter "FullyQualifiedName~<Class>"`); `ViewTests` if a view changed |
| High | Save schema or migrations, `WorldHash`, `GameCommand`s and the journal, the day loop, randomness, shared infrastructure, dependency upgrades, anything touching many systems | Everything in the table above, including the benchmark and the determinism check |

Before a pull request, run everything, whatever the tier.

## Reading failures

- **Read the summary, not the whole log.** `dotnet test` ends with one line per project; failed tests are listed with their message. For a build, the errors are the lines containing ` error `. Avoid pasting whole logs into an AI session.
- **Formatting failed:** run `dotnet format` and commit the result.
- **A warning failed the build:** fix the cause; don't suppress it. If a rule is wrong for the project, change `.editorconfig` with a comment saying why.
- **Coverage below the minimum:** the CI summary shows the rates. Add tests for the code you changed.
- **World hash differs:** see the debugging skill (`.claude/skills/debugging/SKILL.md`).
- **A flaky test:** run it alone. If it passes alone and fails under load, it has a timing assumption. Fix it, or record it in the pull request; never call it passing if it didn't pass.

## Existing problems

Known problems that are not your change: report them, don't fix them on the way unless asked. As of December 2026:

- `xunit` 2.9.3 in `Clubhouse.Tests` is deprecated. Moving to xUnit v3 needs the newer test platform (pull request #18 was closed for that reason).
- An autosave can fail now and then if the save list is reading that slot at the moment it is replaced. The status bar says so, and the next autosave goes ahead; this is not fixed yet.

Say in the pull request which failures were there before your change.

## Adding a check

Add a check when a kind of problem has happened, or would be expensive if it did. A new check should:

- run in CI for pull requests (in `ci.yml` if it needs the build; its own workflow only if it doesn't);
- fail with a message that says what to do;
- start as a warning if existing code would fail it, and become an error once that is fixed;
- be listed in the table above.

Keep workflows on `permissions: contents: read` unless a job needs more, and grant extra permissions to that job only.

## Limits

- CI runs on Windows only, the game's platform. The CodeQL scan runs on Linux, without building.
- Coverage counts only `Clubhouse.Tests`, not the headless view tests.
- Benchmark timings on CI runners are indicative only.
- The Claude Code hooks need Python on the path. Without it, they report an error and don't run.
