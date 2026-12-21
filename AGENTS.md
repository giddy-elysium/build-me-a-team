# AGENTS.md

Working instructions for AI agents on Clubhouse, an original football club management game: C#/.NET 10, Avalonia 12, SQLite saves. This is a living document: change it when it stops matching how the project works.

## Where things are

- **Product direction:** [PROJECT_VISION.md](PROJECT_VISION.md). Read it before proposing a significant feature or a change of direction. It describes ambition, not requirements, and its future opportunities are not tasks.
- **Rules and checks:** [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md). It covers the determinism rules, the tests each kind of change needs, code style, and commit types. Follow it rather than re-deriving it.
- **Designs, plans and acceptance criteria:** the [GitHub wiki](https://github.com/giddy-elysium/build-me-a-team/wiki). Tests use the wiki's AC IDs in their display names, such as `AC-134`.
- **Layout:** [docs/PROJECT_MAP.md](docs/PROJECT_MAP.md) maps the layers, the areas of each project, where tests go, and where to look first for common tasks. Open it when a task touches an area you don't know yet, instead of exploring folders.
- **Workflows:** step-by-step skills in `.claude/skills/`: `feature-development`, `ui-design`, `review-checklist`, `debugging`, `testing` and `refactoring`. Each `SKILL.md` starts with a one-line description of when it applies. Read only the one that fits the task.

## Working efficiently

- Find code with targeted searches (a type name, a command name, a catalogue key) rather than reading whole folders. Most features follow the same path: Core rule → `GameCommand` → App view-model → Desktop view → tests.
- Read only the files the task touches, plus their tests. Several view-models and painters run to many hundreds of lines, so read the part you need.
- Keep replies and docs short. Don't cut verification to save tokens.

## Building on what exists

- Understand a feature before changing it. Check its tests, and the wiki page if it has one.
- Reuse what is there before adding a parallel version:
  - `ActionPage.Act` for screen actions;
  - `Choice`, `StatTile` and `ProjectRow` for common UI data;
  - `Format` for money and dates;
  - `Projects.Commit` for any building work;
  - the Iso kit for any new isometric art.
- Experiments and redesigns are welcome, including replacing what exists. Prefer complete, working slices to scaffolding, unless a prototype was asked for.
- Don't build abstractions ahead of a second real use.

## Changes that are expensive to undo

These are the foundations the vision calls hard to reverse. Each needs care in every change.

- **Determinism:** the same seed and the same commands always give the same world. New state goes into `WorldHash.Compute` and the save in the same change.
- **Saves:** a schema change bumps `SaveSchema.Version` and adds a step in `Data/Migrations.cs`. Make the step safe to re-run: guard it with `HasTable`/`HasColumn`. Old saves must still load; golden saves are in `tests/golden`.
- **Journals:** every player action is a `GameCommand` with its own `[JsonDerivedType]` name. New optional fields use `JsonIgnore(WhenWritingDefault/WhenWritingNull)` so old journals replay unchanged.
- **Computer-run clubs** call the same Core functions as the player. A new option must default to the old behaviour unless the change is meant to rebalance.

## Asking first

Ask the owner before:
- destructive or hard-to-reverse actions, such as deleting branches or files, force-pushing, or rewriting history;
- large changes outside the task;
- anything that changes the balance of the whole game, or the art direction the owner chose.

Say what you assumed and what you traded off when it matters.

## Git and changelog

- Work on a `feature/<topic>` branch. Never commit to `main`.
- Commit messages and PR titles start with `Added:`, `Changed:`, `Fixed:`, `Removed:`, `Deprecated:` or `Security:`, and say what changed in plain words.
- Add a CHANGELOG entry for anything a player would notice.
- Files are UTF-8 without a BOM, with LF line endings (`.gitattributes`). Keep them that way when editing with scripts.
- The owner merges pull requests.

## Verifying

Match the checks to the risk, using the tiers in [docs/QUALITY_CHECKS.md](docs/QUALITY_CHECKS.md) (open it when deciding what to run, or when a check fails). Run the ones the change could break, and run all of them before a pull request:

```bash
dotnet build -c Release -warnaserror          # CI treats every warning as an error
dotnet test -c Release                        # both test projects; about 2 minutes
dotnet format --verify-no-changes             # code style (.editorconfig)
dotnet run -c Release --project src/Clubhouse.Headless -- benchmark --seasons 20 --seed 1
```

- CI also needs coverage of Core and Data at or above 90% of lines and 85% of branches, checks determinism, journal replay and vulnerable packages, and runs CodeQL. Documentation-only changes skip the build and tests.
- For any change to tokens or icons, edit `docs/design-system`, then run `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests`. Never edit the generated `Theme/Icons.axaml` or the tokens file by hand.
- Views are checked headless in `tests/Clubhouse.Desktop.Tests/ViewTests.cs`. Avalonia gives each `UserControl` its own name scope, so find a control through its parent control's name.
- Report results as they were. Never say tests pass unless they ran and passed here. Keep failures that were there before your change apart from new ones, and list flaky tests and anything left undone.

## Documentation

- Update docs when a decision makes them wrong. Don't copy the same fact into several files: link to where it lives.
- Leave `PROJECT_VISION.md` alone for routine features. Change it only when the game's identity, audience, pillars or direction change.

## Adding to these instructions

As the project matures, put specialist guidance in its own file and link it here rather than growing this one. Examples are skills, an architecture overview, extra quality gates, and area-specific rules for art, saves or balance.
