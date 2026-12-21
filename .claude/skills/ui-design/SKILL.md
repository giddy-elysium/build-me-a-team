---
name: ui-design
description: Design or change Clubhouse screens, styles, icons, tokens or isometric art (stadium, campuses, estate). Use when a task touches XAML views, Theme styles, docs/design-system, painters or the Iso kit. Not for game rules (use feature-development).
---

# UI design

## When to use

- A new or changed view, component style, icon, colour, type or spacing.
- Isometric art: the stadium, the campuses, estate buildings.

## Ground rules

- **Keep the owner's art direction.** The stadium and campus looks were chosen by the owner; change them only when asked, and ask before changing direction.
- **No decorative controls.** Every button does something; no demonstration data in production screens.
- **Original work only.** Don't copy another game's interface or assets.

## Workflow

1. **Find the pieces** in [docs/PROJECT_MAP.md](../../../docs/PROJECT_MAP.md) (*App and Desktop*). Read the view, its view-model, and the part of the painter you need.
2. **Styles and tokens:**
   - Colours, type, spacing and icons live in `docs/design-system` (`tokens.json`, `icons.json`, `icons/line/*.svg`). Regenerate with `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests`. Never edit `Theme/Tokens.axaml`, `Theme/Typography.axaml` or `Theme/Icons.axaml` by hand.
   - Component styles go in `src/Clubhouse.Desktop/Theme/Controls.axaml`, in the gallery, and in the [brand book](../../../docs/design-system/README.md).
3. **Isometric art:** draw with the kit in `src/Clubhouse.Desktop/Iso`; building data lives in `src/Clubhouse.App/Content/art.json`. Painters and canvases are in `src/Clubhouse.Desktop/Controls`.
4. **Look at it.** Run the gallery: `dotnet run --project src/Clubhouse.Desktop -- --gallery`. For larger redesigns, offer the owner options to choose from before building.
5. **Test the view** in `tests/Clubhouse.Desktop.Tests/ViewTests.cs`. Each `UserControl` has its own name scope, so find a control through its named parent.

## Outcome

A screen or piece of art that loads and binds without errors headless, matches the design system, and has a screenshot ready for the pull request.
