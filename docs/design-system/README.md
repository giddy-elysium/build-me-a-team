# Clubhouse

Run the whole club. A calm, data-first look on pitch green, with amber kept for the moments that need you.

This is the design system for Clubhouse, a text-first football club management game for Windows. It covers the colours, type, spacing, icons and components that the desktop app and every design mockup use. The decisions behind it are in the wiki: [Game Screen Design](https://github.com/giddy-elysium/build-me-a-team/wiki/Game-Screen-Design).

## Where it lives

| What | Where |
|---|---|
| Tokens: colours, type, spacing, radii, sizes | `docs/design-system/tokens.json` (the source) |
| Icons | `docs/design-system/icons.json` (the source), with SVGs generated into `icons/line/` and `icons/game/` |
| The app's theme | `src/Clubhouse.Desktop/Theme/`. `Tokens.axaml`, `Typography.axaml` and `Icons.axaml` are generated from the JSON; `Controls.axaml` holds the hand-written component styles |
| A live view of everything | Run the app with `--gallery`. The headless tests also render it to `snapshots/design-system.png` |

To change the system, edit the JSON and run `CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests`. That rewrites the generated files. Without the variable, the same test fails whenever the generated files and the JSON disagree.

## Voice and words

- Plain British English, short sentences, the words a manager uses: *squad*, *line-up*, *fixtures*, *the board*.
- Talk to the player as "you": "Bid £450k for Tomas Rybar?", "Your call."
- Money is `£950`, `£12.5k`, `£3.40m`. Dates are `Sat 12 Sep 2026`, or `12 Sep 2026` in tables.
- Messages say why: "That's above your £300k approval limit, so it's your call."
- Buttons are verbs: Approve, Reject, Offer contract, Continue.
- Never colour alone: a status has a word or a shape as well ("Injured", the cross icon).

## Colour

The look has two layers:

- **Chrome** (`chrome-900`, pitch green) for the frame: the sidebar, the top bar, and hero cards such as the next match. Text on chrome uses `chrome-ink`, `chrome-muted` for inactive items, and `chrome-label` for group labels.
- **Paper** for the work: `paper` as the page background, with `surface` cards on it bordered by `line`. Text is `ink`, with `ink-muted` for secondary text.

`green-600` is the primary colour: the main button on a screen, the selected sidebar item and Continue. `green-100` tints your club's row and selected filters.

**Amber means "needs you", and nothing else.** `amber-400` is used for badges and the Continue stop count, `amber-100` for needs-you tints, and `amber-800` for text on that tint. Never use amber for decoration.

Status colours always come with a word or a shape:

| Meaning | Colours |
|---|---|
| Good | `green-100` / `green-700` |
| Warning | `amber-100` / `amber-800` |
| Bad | `red-100` / `red-800`, `red-600` for losses and red cards |
| Information | `blue-100` / `blue-800`, `blue-600` for loans and play-off places |

**Area colours** (`area-today`, `area-team`, `area-club`, `area-competition`, `area-you`, each with a `-tint`) mark which part of the club a page belongs to. Use them only on icon tiles and page-header bands, never on text or buttons.

Position chips use `pos-gk`, `pos-df`, `pos-mf` and `pos-fw` with white text.

The club's own kit colours will theme the top bar once clubs carry kit colours in the world. Text there switches between white and `ink` to stay readable.

## Type

- **Space Grotesk** (bold) for display text: `page-title` 28, `hero-title` 24, `section-title` 20, `card-title` 17, and `figure` 26 for big numbers.
- **Inter** for everything else:
  - `body` 14/20 is the default
  - `body-strong` for names and unread items
  - `message` 16/26 for an open inbox message
  - `button` 15 bold
  - `small` 13 and `caption` 12 for secondary lines
  - `label` 11 in upper case with tracking, for sidebar groups and kickers

The app ships both fonts. In the app, apply a style with its class name, for example `<TextBlock Classes="page-title" />`.

## Layout

The game screen ("the mix") has six levels:

1. **Top bar**, always there: club and position, this week's strip, search, balance, Save, and Continue with what it will stop for.
2. **Sidebar groups:** Today (Home, Inbox, Calendar) · Team (Squad, Tactics, Staff) · Club (Scouting, Transfers, Loans, Finances, Stadium, Board) · Competition (Tables, Fixtures, Match centre) · You (Career and jobs, Saves). It is `sidebar-width` wide and collapses to `rail-width` icons on small windows.
3. **Page:** area icon, `page-title` and a breadcrumb.
4. **Sub-tabs:** pills under the title, at most six.
5. **Content:** a table, list or form, with filters on the content itself.
6. **Detail panel:** opens on the right (`detail-panel-width`) when a row is picked. Actions live here.

Rules:

- Any page is at most three clicks away.
- Continue and Save never move.
- Back and Forward work like a browser.
- The page gutter is `space-7`, cards sit `space-5` apart, and cards have `space-5` padding.

## Shape and depth

- Corners: `radius-sm` for chips, `radius-md` for buttons, inputs and sidebar items, `radius-lg` for cards, `radius-full` for pills, avatars and badges.
- Depth comes from borders and the chrome/paper contrast, not shadows. There are no gradients.

## Iconography

- **Line icons** sit on a 24px grid with a 1.7 stroke and round caps and joins, drawn in the current text colour.
  - Navigation and buttons use them at `icon-size` (20px). Use the bold stroke (2.6) below 16px.
  - In the app: `<c:LineIcon Data="{StaticResource Icon.Squad}" />`.
- **Game icons** keep fixed colours: match events, player status, trends and money. Each has its own shape so it reads without colour.
  - In the app: `<Image Source="{StaticResource GameIcon.Injury}" />`.
- **Tiles** (a white line icon on an area colour) are used only for inbox categories.

## Components

In the app these are style classes in `Theme/Controls.axaml`:

| Component | Class | Use |
|---|---|---|
| Primary button | `Button.primary` | The main action; Continue |
| Secondary button | `Button.secondary` (also `ToggleButton.secondary`) | Reject, Cancel, Compare; tools drawn over a map or picture, so they stay readable |
| Button on chrome | `Button.on-chrome` | Buttons in the top bar and hero cards |
| Amber button | `Button.amber` | Only to answer something waiting on the player |
| Smaller and icon-only buttons | `.sm`, `.icon` | Add to any button (`.sm` also to a `ToggleButton`). Icon buttons need a tooltip |
| Card | `Border.card` | Every panel on paper |
| Hero | `Border.hero` | A chrome-coloured feature card, such as the next match |
| Stat tile | `Border.tile` | A big number with a caption |
| Status chip | `Border.chip` plus `.good`, `.warn`, `.bad`, `.info` or `.neutral` | Always with a word |
| Position chip | `Border.pos` plus `.gk`, `.df`, `.mf` or `.fw` | |
| Count badge | `Border.badge` | Needs-you counts |
| Sidebar item | `Button.nav`, plus `.selected` for the page on screen | On chrome. Collapses to icons on narrow windows |
| Sub-tabs | `ListBox.subtabs` | Pills under the page title |
| Detail panel | `Border.panel` | The right-hand panel for a picked row, `detail-panel-width` wide |
| Area tile | `Border.area-tile` (`.sm` for 32px) | A white line icon on an area colour: page headers and inbox categories only |
| Week day | `Border.week-day` (`.today`) | A day in the top bar's week strip |
| Crest | `Border.crest` | Club initials in the club's kit colours |
| Your row | `Border.yours` | Tints the player's club in tables |
| Kind | `c:Kind.Class="{Binding …}"` | Sets a chip's `.good`, `.warn`, `.bad`, `.info` or `.neutral` from a bound value |

## Accessibility

- Text contrast is at least 4.5:1, and the token notes give the ratios. Controls and icons are at least 3:1.
- Buttons and inputs are at least `control-height` (44px).
- Colours that must be told apart also differ in lightness.
- Every status has a word or a shape as well as a colour.
- The app is light-only for now; a dark theme will be a second set of colour values for the same token names.
