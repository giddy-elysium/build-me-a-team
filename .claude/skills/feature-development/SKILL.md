---
name: feature-development
description: Build or change a Clubhouse game feature end to end (Core rule, command, view-model, view, tests). Use when a task adds or changes gameplay, a player action, a screen's behaviour, or saved state. Not for pure art or styling work (use ui-design) or for chasing a bug (use debugging).
---

# Feature development

## When to use

- A new rule, player action, screen behaviour or piece of saved state.
- A change to how an existing feature works.

## Workflow

1. **Understand first.** Find the feature with a targeted search (type, command or catalogue key). Read its tests and its wiki page if it has one. Use [docs/PROJECT_MAP.md](../../../docs/PROJECT_MAP.md) to find the area; don't read whole folders.
2. **Look for what to reuse** (AGENTS.md, *Building on what exists*): `ActionPage.Act`, `Choice`/`StatTile`/`ProjectRow`, `Format`, `Projects.Commit`, the Iso kit.
3. **Build along the usual path**, one layer at a time:
   - Core rule in `src/Clubhouse.Core` (pure, seeded through `Rng.For`, payments through `Ledger.Run` with a stable key).
   - A `GameCommand` record with its own `[JsonDerivedType]` name; new optional fields use `JsonIgnore(WhenWritingDefault/WhenWritingNull)`.
   - The App view-model in `src/Clubhouse.App`.
   - The view in `src/Clubhouse.Desktop/Views`.
4. **If the change adds state:** add it to `WorldHash.Compute` and the save in the same change; bump `SaveSchema.Version` and add a guarded step in `src/Clubhouse.Data/Migrations.cs`.
5. **Computer-run clubs** call the same Core function, and a new option defaults to the old behaviour.
6. **Tests:** add those the change needs from the table in [docs/CONTRIBUTING.md](../../../docs/CONTRIBUTING.md#tests). The testing skill has the commands.
7. **Changelog** entry if a player would notice. Commit with an `Added:`/`Changed:`/`Fixed:` prefix on the feature branch.

## Outcome

A complete, working slice: rule, command, screen and tests, with saves and journals still loading. Report what was verified, and what was assumed or left undone.
