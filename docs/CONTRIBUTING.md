# Contributing

## Workflow

1. Create a branch from `main`, named `feature/<topic>` (or `fix/<topic>`). Never commit to `main` directly. A large piece of work, such as a milestone built in slices, can stay on one branch for a while: commit each slice with its own prefixed message, and merge `main` into the branch when it moves on.
2. Make the change, and add an entry under `Unreleased` in [CHANGELOG.md](../CHANGELOG.md).
3. Run the checks CI runs:

   ```bash
   dotnet format --verify-no-changes
   dotnet build -c Release -warnaserror
   dotnet test -c Release --collect:"XPlat Code Coverage"
   dotnet run -c Release --project src/Clubhouse.Headless -- benchmark --seasons 20 --seed 1
   ```

   Coverage of `Clubhouse.Core` and `Clubhouse.Data` must stay at or above 90% of lines and 85% of branches. The benchmark must end with `Plausibility: PASS` and `Save size: PASS`.
4. Open a pull request, and link its issue with `Closes #123`. CI runs the `build` job (lint, build, tests, coverage, determinism, save and replay, benchmark), and the `check` job checks the pull request title.
5. The owner merges once CI passes, with a merge commit, so each commit on the branch stays in the history of `main`.

If the change affects design, balance or results recorded in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki), update the wiki page in the same piece of work.

## Rules the simulation depends on

- **Determinism.** Never use `System.Random`, `DateTime.Now` or anything else that varies between runs inside `Clubhouse.Core`. Every random decision comes from `Rng.For(seed, purpose, …)` with its own purpose and scope, so results don't depend on the order things run in or on threads. Analyzer rule CA5394 flags `System.Random`.
- **Idempotency.** Batch jobs (wage runs, rollover steps, fixture generation, payments) run inside `world.Ledger.Run(key, …)` with a key unique to that job and period, so running them twice changes nothing.
- **One event stream.** Anything that comes out of a match (stats, commentary, cards, injuries) is derived from its `MatchEvent`s. Don't record match outcomes anywhere else.
- **The world hash and the save.** New state goes into `WorldHash.Compute` and into the save (`SaveFile` and `SaveSchema` in `Clubhouse.Data`) in the same change. The AC-24 round-trip test compares every field of a saved and loaded world, so it fails if the save misses something.
- **Player commands.** Everything the player does goes through `GameSession.Execute` as a `GameCommand`, so it reaches the command journal and replays. A new command gets its own `[JsonDerivedType]` name, and a released name never changes.
- **Scale.** The world will grow to tens of nations and 300,000+ people. Avoid work that scans every person every day when a cached index or a weekly job will do, and check the benchmark timings.

## Tests

A change isn't done until it brings the tests for what it changes:

| The change | Tests it adds | Where |
| --- | --- | --- |
| Simulation logic in `Clubhouse.Core` | Unit tests, including edge cases and invalid input | `tests/Clubhouse.Tests/CoreTests.cs` |
| Behaviour with an acceptance criterion in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria) | A Given/When/Then test with the AC ID in its display name, such as `AC-08 Dismiss staff with severance` | `tests/Clubhouse.Tests/AcceptanceTests.cs` |
| New random decisions or new state | Same seed gives the same world hash, serial and parallel (extend AC-26) | `tests/Clubhouse.Tests/AcceptanceTests.cs` |
| A batch job or a payment | Running it twice changes nothing (as AC-03 does for the rollover) | `tests/Clubhouse.Tests/AcceptanceTests.cs` |
| Balance: economics, development, the board, AI decisions | Run the 20-season benchmark. Add a check to `Plausibility` for anything that could drift, and record the results in the wiki | `src/Clubhouse.Core/Simulation/Plausibility.cs` |
| New state, or a change to the save | The AC-24 round trip passes with the new state set to a non-default value | `tests/Clubhouse.Tests/PersistenceTests.cs` |
| A player command | Add it to `SessionTests.AllCommands`: it must round-trip through the journal and run through the session | `tests/Clubhouse.Tests/SessionTests.cs` |
| Screen logic: what a screen shows, what a button sends | A view-model test that drives it as the window would | `tests/Clubhouse.Tests/AppTests.cs` |
| A new or changed view | It loads and binds without errors in the headless test; check it in the app and add a screenshot to the pull request | `tests/Clubhouse.Desktop.Tests/ViewTests.cs` |
| Colours, type, spacing or icons | Edit `docs/design-system/tokens.json` or `icons.json`, then run `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests` to regenerate the theme and the icon SVGs. Commit the JSON and the generated files together | `tests/Clubhouse.Desktop.Tests/DesignSystemTests.cs` |
| A new component style | Add it to `Theme/Controls.axaml` and to the gallery (`--gallery`), and list its class in the [brand book](design-system/README.md) | `tests/Clubhouse.Desktop.Tests/ViewTests.cs` |
| A headless command | Run it and paste the output in the pull request | — |

## Code style

`.editorconfig` defines the style, and `dotnet format` applies it. Builds run the .NET analyzers at the `latest-recommended` level, and CI treats every warning as an error. If a rule doesn't fit the project, turn it off in `.editorconfig` with a comment explaining why, rather than suppressing it in the code.

Files use LF line endings and UTF-8 without a byte-order mark (`.gitattributes` and `.editorconfig` enforce this).

## Issues

New issues use the **Plan a change** form, which asks for the user story, problem, scope, acceptance criteria and verification. Check the [milestones](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria) first, and extend an existing issue when it already covers the outcome.

## Pull request titles and commit messages

Titles and commit messages start with one of the six [Keep a Changelog](https://keepachangelog.com/en/2.0.0/) change types:

| Type | Use for |
| --- | --- |
| `Added` | New features |
| `Changed` | Changes to existing behaviour |
| `Deprecated` | Features that will be removed soon |
| `Removed` | Features that have been removed |
| `Fixed` | Bug fixes |
| `Security` | Vulnerability fixes |

For example: `Fixed: rollover paid merit money twice after a retry`. When a change covers more than one type, use the main one in the title and list the others in the body.

## Changelog

[CHANGELOG.md](../CHANGELOG.md) follows [Keep a Changelog 2.0.0](https://keepachangelog.com/en/2.0.0/) and [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

- Write each entry for people playing the game, not as a copy of the commit log.
- Mark breaking changes with **Breaking:**. Any change that stops an older save loading is breaking. Before the first release the save schema can still change in place; after it, a schema change needs a new `SaveSchema.Version` and a migration.

## Releasing

1. In `Directory.Build.props`, set `Version` to the new version.
2. In `CHANGELOG.md`:
   - rename `Unreleased` to `## [x.y.z] - YYYY-MM-DD`
   - add a new empty `Unreleased` section above it
   - update the comparison links at the bottom
3. Merge the release pull request.
4. Tag the release on `main`:

   ```bash
   git tag -a vx.y.z -m "x.y.z"
   git push origin vx.y.z
   ```

Pushing the tag creates a GitHub Release, using that version's changelog section as its notes.
