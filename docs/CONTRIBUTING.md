# Contributing

## Workflow

1. Create a branch from `main`, named `feature/<topic>` (or `fix/<topic>`). Never commit to `main` directly.
2. Make the change, and add an entry under `Unreleased` in [CHANGELOG.md](../CHANGELOG.md).
3. Run the checks CI runs:

   ```bash
   dotnet format --verify-no-changes
   dotnet build -c Release -warnaserror
   dotnet test -c Release --collect:"XPlat Code Coverage"
   dotnet run -c Release --project src/Clubhouse.Headless -- benchmark --seasons 20 --seed 1
   ```

   Coverage of `Clubhouse.Core` must stay at or above 90% of lines and 85% of branches. The benchmark must end with `Plausibility: PASS`.
4. Open a pull request, and link its issue with `Closes #123`. CI runs the `build` job (lint, build, tests, coverage, determinism, benchmark), and the `check` job checks the pull request title.
5. Squash-merge once CI passes. The pull request title becomes the commit message on `main`.

If the change affects design, balance or results recorded in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki), update the wiki page in the same piece of work.

## Rules the simulation depends on

- **Determinism.** Never use `System.Random`, `DateTime.Now` or anything else that varies between runs inside `Clubhouse.Core`. Every random decision comes from `Rng.For(seed, purpose, …)` with its own purpose and scope, so results don't depend on the order things run in or on threads. Analyzer rule CA5394 flags `System.Random`.
- **Idempotency.** Batch jobs (wage runs, rollover steps, fixture generation, payments) run inside `world.Ledger.Run(key, …)` with a key unique to that job and period, so running them twice changes nothing.
- **One event stream.** Anything that comes out of a match (stats, commentary, cards, injuries) is derived from its `MatchEvent`s. Don't record match outcomes anywhere else.
- **The world hash.** New state that affects the game goes into `World.ComputeHash`, so determinism and save tests see it.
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
- Mark breaking changes with **Breaking:**. Once saves exist (S2), any change that stops an older save loading is breaking.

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
