# Project map

A guide for finding code quickly. It lists where things live and how they connect; search for the details. How the parts work together is in [ARCHITECTURE.md](ARCHITECTURE.md). Update this map when a folder or a major system moves.

## Layers

`Core` → `Data` → `App` → `Desktop`, with `Headless` beside Desktop. Each layer depends only on the ones to its left.

| Project | Owns | Never contains |
|---|---|---|
| `src/Clubhouse.Core` | The simulated world and every rule | UI, I/O, `System.Random`, `DateTime.Now` |
| `src/Clubhouse.Data` | SQLite saves, migrations, careers on disk, autosaves | Game rules |
| `src/Clubhouse.App` | View-models: what each screen shows and the commands it sends | Avalonia types (so the ordinary tests cover it) |
| `src/Clubhouse.Desktop` | Avalonia views, canvases, painters, theme | Game rules |
| `src/Clubhouse.Headless` | The command-line runner: match, simulate, benchmark, career, save, load, replay | |

**Entry points:**
- `Desktop/Program.cs`: the app; `--gallery` opens the design system, `--root DIR` sets where careers are kept.
- `Headless/Program.cs`: the command-line runner.
- `Core/Simulation/GameSimulator.cs`: the day loop, `BeginDay`/`FinishDay`.
- `Core/Sessions/GameSession.cs`: runs and journals player commands.
- `App/ShellViewModel.cs`: the sidebar, navigation, Continue, and the page list.

## How a feature flows

1. **The rule:** in a Core area folder (below).
2. **Its state:** `Core/Domain/*` (World, Club, Entities, Market, Career). New state also goes into `Core/Domain/WorldHash.cs`, and into `Data/SaveFile.cs` + `Data/SaveSchema.cs` + `Data/Migrations.cs`.
3. **The player's action:** a record in `Core/Sessions/GameCommands.cs`, registered with `[JsonDerivedType]`.
4. **The screen:** a view-model in `App/*ViewModel.cs` (pages derive from `PageViewModel`, or `ActionPage` when they send commands), its view in `Desktop/Views/*View.axaml`, and its template in `Desktop/App.axaml`. Sidebar items are in `ShellViewModel`.
5. **Tests:** see Testing below.

## Core areas

| Area | Where |
|---|---|
| Day loop, season rollover, economics, squad life cycle, plausibility checks | `Core/Simulation/` |
| Match engine, events, commentary | `Core/Match/` (all match output is derived from `MatchEvent`s) |
| Leagues, fixtures, tables | `Core/Competition/` |
| Transfers, valuation, AI market | `Core/Market/` |
| Board objectives, confidence, dismissal | `Core/Boards/BoardRoom.cs` |
| The player's career, delegation, decisions, Continue | `Core/Careers/` |
| Staff, inbox notes, stadium, facilities, maintenance, ground rules, training, academy, campus plots | `Core/Clubs/` |
| Building projects: scheduling, staged payments, proposals, cancelling | `Core/Clubs/Projects.cs`, `Masterplan.cs` |
| Season snapshots (history) | `Core/Clubs/SeasonSnapshots.cs` |
| Estate: map, land market and value, buildings, revenue | `Core/Estate/` |
| Facility and building catalogue (data) | `Core/Content/infrastructure.json`, read by `Core/Infrastructure/Catalogue.cs` |
| World generation, kits, history before the save | `Core/Generation/` |
| Seeded randomness | `Core/Random/Rng.cs` (`Rng.For(seed, purpose, …)`) |

## App and Desktop

- **Calendar:** `App/CalendarEvents.cs`. Its providers compute events from game state; nothing is stored. Paired with `CalendarViewModel.cs`.
- **Projects page and timeline:** `App/ProjectsViewModel.cs` (also `ProjectTermsChoice`, the shared start and payment choice), `App/ProjectTimeline.cs`.
- **Grounds pages:**
  - `InfrastructureViewModel.cs` and `InfrastructureHeadquarters.cs`: the Overview.
  - `ClubViewModels.cs`: Stadium, Board, Finances, and shared rows such as `ProjectRow`.
  - `FacilitiesViewModel.cs`: Facilities, Training centre and Youth academy.
  - `EstateViewModel.cs` and `GroundRulesViewModel.cs`.
- **Shared view-model pieces:**
  - in `App/Navigation.cs`: `ActionPage.Act`, `Choice`, `Meter`;
  - in `App/Infrastructure.cs`: `Format` (money, dates);
  - in `App/HomeViewModel.cs`: `StatTile`.
- **Art:**
  - `Desktop/Iso/`: the isometric kit (palette, primitives, chunk cache).
  - `Desktop/Controls/StadiumPainter*`, `CampusPainter`, `EstateCanvas`: painters and canvases.
  - `App/GroundScene.cs`, `CampusScene.cs`, `ArtCatalogue.cs`: what to draw.
  - `App/Content/art.json`: building art data.
- **Theme:**
  - `Desktop/Theme/Controls.axaml`: component styles. Its first comment lists the style classes.
  - `Tokens.axaml`, `Typography.axaml` and `Icons.axaml` are generated from `docs/design-system/`. Don't edit them by hand.

## Testing

| Project | What | Notes |
|---|---|---|
| `tests/Clubhouse.Tests` | Core, Data and view-model tests; acceptance tests named after wiki AC IDs | Helpers: `TestWorlds.cs` (`New`, `WithCareer`), `AppTests.NewCareer` (a full shell), `WorldComparer.cs` |
| `tests/Clubhouse.Desktop.Tests` | Headless Avalonia: every view loads and binds (`ViewTests.cs`), painters, the design system | `Reference/` holds the frozen stadium painter for pixel checks |
| `tests/golden/` | Saves from older versions, which must keep loading | |

Run a slice of tests while working, then the full suite before a PR:

```bash
dotnet test tests/Clubhouse.Tests --filter "FullyQualifiedName~ProjectLifecycleTests"
dotnet test tests/Clubhouse.Tests --filter "DisplayName~AC-134"
```

Which checks to run, and how to read their failures: [QUALITY_CHECKS.md](QUALITY_CHECKS.md). Which tests a change must add: [CONTRIBUTING.md](CONTRIBUTING.md#tests).

## Where to look first

| Task | Start at |
|---|---|
| A rule or a number in the simulation | The Core area folder; then search the inbox or news text the player sees |
| A new screen or a change to one | The view-model in `App/`, then its `.axaml` in `Desktop/Views/` |
| A new player action | `GameCommands.cs` and the Core function it calls |
| A save change | `SaveSchema.cs` → `SaveFile.cs` → `Migrations.cs` → `WorldHash.cs` → `PersistenceTests.cs` |
| A facility or building | `infrastructure.json` and `Catalogue.cs`, then its art in `art.json` |
| Balance or economy drift | `Simulation/Economics.cs`, `Plausibility.cs`, the headless `benchmark` command |
| A calendar event | The provider in `CalendarEvents.cs` |
| Colours, type, icons | `docs/design-system/` (see the design-system README) |
| Designs and acceptance criteria | The [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki), only when the task needs them |
