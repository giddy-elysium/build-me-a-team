# Clubhouse

[![CI](https://github.com/giddy-elysium/build-me-a-team/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/giddy-elysium/build-me-a-team/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/tag/giddy-elysium/build-me-a-team?label=version&sort=semver)](CHANGELOG.md)
[![License: proprietary](https://img.shields.io/badge/license-proprietary-red.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](global.json)
[![Dependabot](https://img.shields.io/badge/Dependabot-enabled-025E8C?logo=dependabot&logoColor=white)](.github/dependabot.yml)
[![Keep a Changelog v2.0.0](https://img.shields.io/badge/changelog-Keep%20a%20Changelog%20v2.0.0-%23E05735)](CHANGELOG.md)

Clubhouse is a single-player football club management game for Windows. It is built on data and text, with illustrated grounds and a calendar you can see.

You run the whole club: the first team, recruitment, staff, finances and the stadium. The board sets your budget and can sack you, and your career carries on in the same living world when it does.

The desktop app lets you start or load a career, read and answer the inbox, Continue, and look at your squad and the league tables. Club screens (tactics, staff, transfers, the stadium, finances) and live matches come next in the [milestones](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria); until then the whole simulation also runs from the command line.

## Getting Started

### Requirements

- **.NET SDK 10** (10.0.100 or later). The version is pinned in `global.json`. On Windows: `winget install --id Microsoft.DotNet.SDK.10 --source winget`.

### Build, test and run

```bash
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/Clubhouse.Desktop
```

Add `-- --gallery` to see the design system's colours, type, components and icons instead.

The app keeps careers in `%LOCALAPPDATA%\Clubhouse\careers`. Pass `--root DIR` after `--` to keep them somewhere else.

### Headless commands

| Command | What it does |
| --- | --- |
| `match --seed S` | Print one full match with commentary and a statistics table |
| `simulate --seed S --seasons N` | Play N seasons and print each season's champions, promotions, relegations and top scorers, the transfer totals and biggest fees, then the world hash |
| `benchmark --seed S --seasons N` | Time matches, days, weeks and seasons, measure memory, and check that the world stays plausible (default 20 seasons). Exits with an error if a check fails |
| `career --seed S --seasons N [--club C] [--verbose] [--save-dir DIR [--no-autosave]]` | Play a career with every department delegated: board feedback, sackings, job applications and offers, then the career record. `C` is a club index; `--verbose` prints every inbox item that stopped time. With `--save-dir`, the career is kept on disk in `DIR`: a first save, weekly autosaves and a command journal for each save |
| `save --seed S --seasons N --out FILE` | Play N seasons and write a save file; print its size, how long it took and the world hash |
| `load --save FILE` | Load a save, check it gives back the world hash it was saved with, and print what it holds |
| `replay --save FILE --journal FILE [--until yyyy-MM-dd] [--quiet]` | Re-run a command journal on the save it started from and print the world hash after every day. Two replays that differ show the first day a bug changed the world |

Run them with `dotnet run -c Release --project src/Clubhouse.Headless -- <command>`, for example `-- match --seed 7`. The same seed always gives the same world and the same hash.

### Checks

| Command | What it does |
| --- | --- |
| `dotnet format --verify-no-changes` | Check formatting and code style against `.editorconfig` (`dotnet format` fixes it) |
| `dotnet build -c Release -warnaserror` | Build with compiler and analyzer warnings treated as errors |
| `dotnet test -c Release --collect:"XPlat Code Coverage"` | Run the tests and collect coverage |

CI runs all of these on every pull request, then checks determinism, plays a season on disk and replays its journal, and runs the 20-season benchmark. Each run's summary shows the test count, coverage, the world hash and the benchmark results.

## Project layout

| Folder | Contents |
| --- | --- |
| `src/Clubhouse.Core` | The simulation: world, competitions, match engine, economics, season rollover. No UI or I/O |
| `src/Clubhouse.Core/Clubs` | Key staff, hiring and dismissal, department quality, the inbox, stand expansions |
| `src/Clubhouse.Core/Market` | Player valuation, scouting, bids, transfers, loans and the AI market |
| `src/Clubhouse.Core/Boards` | Board objectives, confidence and dismissal |
| `src/Clubhouse.Core/Careers` | The player's career, delegation, the jobs market and Continue |
| `src/Clubhouse.Core/Estate` | The town around the ground: land, the land market, estate buildings and their revenue |
| `src/Clubhouse.Core/Infrastructure` | The facility and building catalogue, read from `Core/Content/infrastructure.json` |
| `src/Clubhouse.Core/Sessions` | `GameSession` and the player commands it runs and records for the command journal |
| `src/Clubhouse.Data` | Saves in SQLite: the save schema, safe writes, recovery, careers on disk and autosaves |
| `src/Clubhouse.App` | The desktop app's view-models: what each screen shows and the commands it sends. No Avalonia types, so the ordinary tests cover it |
| `src/Clubhouse.Desktop` | The Avalonia desktop app: windows, views and styles |
| `src/Clubhouse.Desktop/Iso` | The isometric drawing kit shared by the stadium, the campuses and the estate; building art data is in `src/Clubhouse.App/Content/art.json` |
| `src/Clubhouse.Desktop/Theme` | The theme: tokens, type and icons generated from the design system, and the component styles |
| `docs/design-system` | The design system's source: tokens, icons and the brand book |
| `src/Clubhouse.Headless` | The command-line runner |
| `tests/Clubhouse.Tests` | Unit tests, acceptance tests named after the wiki's AC IDs, and view-model tests |
| `tests/Clubhouse.Desktop.Tests` | Headless tests that every view loads and binds (xUnit v3, which Avalonia's headless platform needs) |

For a fuller guide to where things are, see the [project map](docs/PROJECT_MAP.md); for how they fit together, see the [architecture](docs/ARCHITECTURE.md).

## Documentation

The design lives in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki):

- [Design brief and the normal week](https://github.com/giddy-elysium/build-me-a-team/wiki/Design-Brief-and-Normal-Week): what you do as manager, delegation, matchday and the stadium.
- [League format and board oversight](https://github.com/giddy-elysium/build-me-a-team/wiki/League-Format-and-Board-Oversight): the divisions, finances, board expectations and dismissal.
- [Architecture and database](https://github.com/giddy-elysium/build-me-a-team/wiki/Architecture-and-Database): modules, the daily pipeline, saves and performance targets.
- [Assumptions and decisions](https://github.com/giddy-elysium/build-me-a-team/wiki/Assumptions-and-Decisions): what was decided, and why.

Docs that must match your checked-out version stay in [docs/](docs/README.md).

## Roadmap

[Milestones and acceptance criteria](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria): each milestone's contents, the order they build in, and the Given/When/Then criteria that decide when each one is done.

## Contributing

See the [contributing guide](docs/CONTRIBUTING.md) for the workflow, the tests each change needs, pull request titles, the changelog and releasing.

## License

Proprietary: all rights reserved. See [LICENSE](LICENSE). No permission is granted to copy, modify, distribute or sell this software.
