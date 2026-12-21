# Architecture

How Clubhouse runs, as built. The design and its reasons are in the wiki's [Architecture and database](https://github.com/giddy-elysium/build-me-a-team/wiki/Architecture-and-Database) page. To find a file, use the [project map](PROJECT_MAP.md).

## The shape

```
Desktop (Avalonia views, painters)      Headless (command-line runner)
        │ binds to                              │
App (view-models, GameWorker)                   │
        │ sends commands                        │
        └──────────────► Core ◄─────────────────┘
                 (the world and every rule;
                  no UI, files, clock or System.Random)
                          ▲
Data (SQLite saves, migrations, careers on disk)
```

`Core` knows nothing about storage or screens. `Data` reads and writes the world; `App` decides what screens show; `Desktop` draws them.

## One world, one writer

- The `World` (`Core/Domain/World.cs`) holds the whole game in memory.
- The player changes it only through `GameSession` (`Core/Sessions/GameSession.cs`), by giving a `GameCommand`. The session runs the command, reports it for the journal, and asks for an autosave when a new week starts.
- In the desktop app, `GameWorker` (`App/Infrastructure.cs`) runs every command one at a time, off the UI thread. Screens read the world only while nothing is running.
- Computer-run clubs call the same Core functions as the player.

## A day

`GameSimulator` (`Core/Simulation/GameSimulator.cs`) runs each day in a fixed order, split in two so the match centre can show the matches live:

1. `BeginDay`: scheduled jobs (monthly money, youth intake, rollover); recovery and training; the market and building work; the jobs market and the player's delegates.
2. `FinishDay`: today's matches, then weekly jobs such as the board's confidence.

Continue runs days until something needs the player.

## Determinism

The same seed and the same commands always give the same world:

- **Randomness** comes from `Rng.For(seed, purpose, …)` (`Core/Random/Rng.cs`): a separate stream for each purpose, so adding one doesn't shift the others.
- **Batch jobs and payments** run through `World.Ledger.Run(key, …)`. A key that has already run does nothing, so a resumed or replayed day can't pay twice.
- **The world hash** (`Core/Domain/WorldHash.cs`) covers everything a save holds. Saves are checked against it, and a diverging replay shows up on the first day it differs.

## Saves and journals

- A career lives in its own folder (`Data/CareerStore.cs`): `career.json`, manual saves, three rotating autosaves, and a command journal for each save (`logs/commands-<saveId>.jsonl`).
- `SaveFile` (`Data/SaveFile.cs`) writes the world to a temporary SQLite file, checks it by loading it back and comparing the hash, then swaps it in and keeps the old file as `.bak`.
- `PRAGMA user_version` holds the schema version (`Data/SaveSchema.cs`). Older saves are upgraded step by step by `Data/Migrations.cs`; saves in `tests/golden` must keep loading.
- `replay --save … --journal …` in the headless runner replays a career from a save and its journal.

## Screens and art

- Each page is a view-model in `App` and a view in `Desktop/Views`. Pages that send commands derive from `ActionPage`.
- Art is split the same way. `App` decides what to draw (`GroundScene`, `CampusScene`, `ArtCatalogue`, from `App/Content/art.json`); `Desktop` draws it with the isometric kit in `Desktop/Iso`. `ChunkCache` there repaints only the parts of a large picture that changed.
- The theme's colours, type and icons are generated from `docs/design-system`.
