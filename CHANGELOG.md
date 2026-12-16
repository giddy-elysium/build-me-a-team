# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/2.0.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Core simulation (S1).** A fictional nation with three divisions (20, 24 and 24 clubs) and about 1,800 players, simulated one day at a time: fixtures, matches, monthly wages, central and commercial income, and a season rollover with honours, promotion and relegation, new budgets and new fixtures.
- A match engine that writes every match as one stream of events. Commentary, statistics, cards, bans and injuries all come from that stream, so they always agree. Tactics (formation, pressing, tempo, defensive line), fatigue and substitutions change how a match plays.
- League tables with configurable tie-breakers (points, goal difference, goals scored, head-to-head, away goals, drawing of lots). A table can always be rebuilt from results.
- Squads that change over time: contract renewals and expiries, retirements, a youth intake each March, player development and decline, and clubs signing free agents.
- The same seed always gives the same world. Season-end and monthly jobs never run twice, even if repeated after a crash.
- `Clubhouse.Headless`, a console runner: `match` prints one match with commentary and stats, `simulate` plays several seasons and prints the honours, and `benchmark` times the simulation and checks that a 20-season world stays plausible.
- Unit and acceptance tests for the S1 criteria in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria).
- CI on every pull request and on pushes to `main` and `release/` branches. It checks formatting and code style, builds with warnings treated as errors, runs the tests with coverage minimums, checks that the same seed gives the same world twice, and runs the 20-season plausibility benchmark. Each run's summary shows the test count, coverage, the world hash and the benchmark results.
- Pull request titles are checked for a Keep a Changelog type, and pushing a version tag creates a GitHub Release from that version's changelog section.
- Dependabot checks NuGet packages and GitHub Actions weekly.
- An issue form that asks for the user story, problem, scope, acceptance criteria and verification.
- This changelog, the MIT licence, a README, and a [contributing guide](docs/CONTRIBUTING.md) that lists the tests each kind of change needs.
- `.editorconfig` with the project's code style, and .NET analyzers in every build.
- **Club control (S1b).** Every club has five key staff (assistant manager, first-team coach, chief scout, head physio, head of youth development), each with a contract and a wage. Their quality matters: a poor physio means longer injuries, a poor coach slower development, a weak head of youth a poorer intake, and a poor assistant picks tired players.
- Hire and dismiss staff. Hiring checks the role is vacant, the asking wage and the wage budget. Dismissal pays the rest of the contract, up to 12 months, once. An empty role runs the department at reduced quality, and the inbox reminds you every week.
- Delegation for first-team selection, recruitment and contracts: Manual, Ask me, Automatic or Automatic (silent), with an approval limit above which the delegate always asks. Every delegated decision is logged with its reason, and switching to Manual takes effect at once.
- An inbox with decisions to approve or reject. **Continue** advances day by day and stops when something needs you: a decision, board feedback, a job offer or a team to pick.
- The board: personality (ambition, patience, prudence, wealth), objectives each pre-season that fit the squad's strength in its division, and confidence built from results, finances and objectives. You get a monthly update with the reason behind each score, a warning below 35, and an ultimatum below 20.
- Dismissal under four rules: a failed ultimatum, a critical objective that can no longer be met, a poor season, or a serious wage overspend after a warning. Nobody is sacked in their first 8 matches except for finances, and overspend inherited from a predecessor isn't held against a new manager. The dismissal letter gives the rule, the scores, the objectives, the record and the compensation.
- AI clubs sack and appoint managers too: a caretaker the same day, and a new manager within 7 to 21 days, chosen by reputation fit, record against expectations, experience and recent form. A board won't re-hire a manager it sacked in the last two years.
- Careers carry on in the same world. Out of work, you can apply for any vacancy, clubs may approach you, and offers arrive in the inbox. Every manager's spells are kept with their record.
- `career` headless command: plays a career with every department delegated and prints the board's feedback, sackings, approaches, offers and the career record. `benchmark` now also reports dismissals, the unemployed-manager pool and staff vacancies.
- **Market and stadium (S1c).** Bid for players at other clubs during the transfer window. A bid is checked against the transfer budget, the wage budget, the player's wage demand and whether he will drop a division; the selling club then accepts, or rejects and names its price. A completed transfer moves the fee once, pays a 10% agent fee, ends the old contract, starts the new one and is kept in the transfer history.
- Player values depend on ability, age, potential for young players and the contract left. Clubs ask more for their three best players and less for transfer-listed players or when in debt. You can transfer-list your own players.
- Loans until the end of the season, with the borrower paying a share of the wage. Players return to their parent club on 30 June.
- Your chief scout handles the market for you: bids within your approval limit, decisions above it, and offers and loan requests for your players (in Ask me mode they wait for you).
- Scouting accuracy: a club judges players it doesn't own with an error that depends on its chief scout's judging (about ±3.4 with no scout, ±0.6 with an excellent one). The same report comes back each time within a season.
- AI clubs buy to strengthen their weakest position (judged through their scouts), list surplus and over-budget players, and loan young fringe players to lower divisions. They trade on Wednesdays in each window and on deadline day, at most two signings per window.
- Stand expansions: a quote (cost per seat by division, 40 days plus a day per 25 seats), paid once from the balance, half the stand closed while it is built, and the new seats added on completion. Above your spending authority the board approves or rejects on its cash reserve and confidence, and says why. AI clubs that sold out last season expand in June.
- `simulate` lists transfer totals and the biggest fees. `benchmark` reports transfers, fees, loans and stand expansions each season, and fails if the market stalls.
- Tests for AC-13 to AC-18, and the transfer-bid version of AC-11.
- **Saves (S2).** A career is kept on disk and survives closing the game. Each career has its own folder with a first save, manual saves and three autosaves that rotate weekly. Several careers can sit side by side.
- Saving never damages the previous save: the new save is written to a temporary file, checked (SQLite's integrity check, then loaded back and compared with the world in memory), and only then swapped in, keeping the previous one as a backup. After a crash or power cut during a save, the previous save is restored and the save list says so.
- A save from a newer version of the game is refused with a message, and the file is left untouched.
- Every player command (Continue, decisions, delegation, team selection, tactics, bids, loans, staff, stand expansions, job applications) is recorded in a command journal next to the save. Replaying a save's journal gives the same world on every day, so a bug can be reproduced and traced to the day it appears.
- Tactics can be set by the player (formation, pressing, tempo and defensive line).
- `save`, `load` and `replay` headless commands. `career --save-dir` plays a career on disk. `benchmark` reports save and load times and save size, and fails if saves grow faster than 6 MB a season.
- Tests for AC-24 to AC-27 and the save-and-load case of AC-03. CI plays a season on disk, replays its journal and checks it ends in the same world.
- **Desktop app (S3a).** Clubhouse now opens in a window (Avalonia, light theme). The start screen lists every career's saves, marking any that were recovered after an interrupted save or can't be read, and starts a new career: your name, a world seed, then a club picked by division, or start out of work.
- The game window shows your club, division, the date and the balance. Navigation on the left opens the inbox, the squad and the league tables. **Continue** runs in the background: the window stays responsive and the date moves as the days pass, and when it stops the inbox opens on the item that needs you.
- Inbox: newest first, unread items in bold, and Approve and Reject on decisions. Opening an item marks it read, and that is recorded in the command journal like every other change.
- Squad: a sortable grid with position, age, ability, potential, fitness, morale, appearances, goals, wage, contract end and availability.
- League tables for every division with your club highlighted and the promotion and relegation places marked, plus your fixtures and results.
- Save with a name from the game window; weekly autosaves carry on, and a failed autosave is reported.
- View-model tests for starting, continuing, deciding, saving and loading a career, and a headless test that every screen loads and binds without errors.
- **Design system.** One source for how Clubhouse looks: colours, type, spacing, radii and sizes in `docs/design-system/tokens.json`, and 30 line icons and 23 coloured game icons (goals, cards, injuries, form, money, the board) in `icons.json`. A [brand book](docs/design-system/README.md) covers voice, colour, type, layout, icons and accessibility.
- The app's theme is generated from those files: pitch-green chrome, Space Grotesk headings (bundled, under the SIL Open Font Licence) with Inter for text, and styles for buttons, cards, chips, position badges, navigation and sub-tabs. A test fails if the generated theme falls out of step with the JSON.
- `--gallery` opens a window showing every colour, text style, component and icon. The headless tests also render it to an image.
- **Club kits.** Every club has kit colours (a shirt and a trim that stands out from it). They are saved with the world. Saves from before kits load with the kits their world seed gives.
- **Home.** The game now opens on Home: what needs you (amber, with a button to open each decision), the next match, your league position, balance, wage bill against budget and the board's confidence, the table around you with your last five results, the latest news, and what is coming up in the next two weeks.
- **Calendar.** Your matches, transfer windows and deadline days, decisions and when they lapse, building work, and the season's fixed dates (youth intake, renewals, end of season, contracts ending), week by week, for the next eight weeks or the rest of the season.
- **Fixtures.** Your season's fixtures and results with W, D or L, and the latest and next round of your division.
- **Saves.** Save under a name, see the career's saves (autosaves included), and load another save without going back to the main menu.
- A picked club in the tables opens a card (manager, ground, reputation, record and form), and a picked player in the squad opens a panel (status, contract, value, season, attributes).
- **Club screens (S3b).** Every page in the sidebar now works, except Match centre, which arrives with the live match in S3c. Each change you make is a journalled command, so it is saved, replayed and recovered like Continue.
- **Tactics.** Pick the formation, pressing, tempo and defensive line, with a line on what each does. The line-up sheet takes the assistant's pick or your own eleven and bench. It catches a wrong line-up before it reaches the game (not eleven starters, no keeper or two), and the saved line-up is used until you clear it.
- **Staff.** Your five key staff with quality, wage and contract, a card on what each role does and how good this one is, dismissal with the severance shown first, and candidates for a vacant role at the wage you offer. Delegation sets each department to Manual, Ask me or Automatic, with an approval limit, beside the delegates' log.
- **Scouting.** Search every player not at your club by name or club (press `/` anywhere), by position, free agents, transfer-listed only and age. Abilities are your chief scout's estimates, with how far out they may be. From the panel you can bid, ask to borrow, or sign a free agent, and it says why when none of those is open.
- **Transfers and loans.** The window, your transfer budget and wage room, the decisions waiting on you (each opens in the inbox), the recruitment log, your transfer list and the season's moves. Loans shows players borrowed and lent out.
- **Squad actions.** From the player panel: put a player on the transfer list or take him off, renew his contract (it shows the wage he wants), or lend him to another club. Renewing a contract is a new command, `renew`.
- **Finances, stadium and board.** The balance, budgets, wage bill, and the season's income and spending by category with every transaction. The stands, crowds and building work, with a price for expanding a stand and whether the board has to agree. The board's confidence and why, its objectives, its character, any warnings, and the four rules under which it dismisses a manager.
- **Career and jobs.** Your record at every club, vacancies (apply while out of work) and job offers.
- **Match centre (S3c).** Continue now stops at kick-off on your match days. Watch the match live, minute by minute, with commentary, the score, statistics (possession, shots, shots on target, expected goals, fouls, cards) and your players' fitness. Make substitutions and change the tactic as it goes; each change applies from the next minute. Pause it, change the speed, skip to full-time, or take the instant result without watching. Between matches the page shows your last match.
- A watched match is the match the game plays. Your changes are kept with the minute they took effect and sent in one new command, `play-match`, so the result, the journal and a replay all agree with what you saw.
- An autosave is made at kick-off of each of your matches, as well as each week.
- **The stadium model (M6a).** The ground now has four corners as well as four stands. A corner starts empty; filling it in adds seats and joins the two stands next to it. A stand can have a second tier (60% more seats, half the stand closed while it is built) and a roof, and so can a filled corner. Each part of the ground has an atmosphere, raised by its roof, a second tier and filled corners next to it. A louder ground gives the home side a little more of the ball and draws a few more people in; a bare one puts a few off.
- The Stadium page shows the ground from above: the pitch in the middle, the stands along the sides and the corners at the corners, each with its seats, roof, tiers and atmosphere. Pick a part to see what can be built there, its cost, build time, what closes while it is built, and whether the board must agree. A new command, `build-stand`, starts a second tier, a roof or a corner.
- New worlds have grounds that fit their division: top-division grounds are roofed, often with second tiers and filled corners; lower ones are barer. A save made before this change loads with single-tier, roofless stands and empty corners.
- **Older saves are brought up to date when loaded (infrastructure slice 1a).** The save format is now version 2. Each version step is a numbered migration that runs on a copy in memory; the save file itself is never changed, and a step that fails says which one. Saves from earlier builds are kept in `tests/golden/` and every build must load them.
- Every finished piece of stadium work is kept in a dated change log, so the ground can be shown as it was on any past date. This is the start of the club's infrastructure history.
- The infrastructure catalogue: what can be built is data shipped with the game, checked when it loads, with aliases so saves keep working when entries are renamed. It starts with the kinds of stand section (terrace, seated, safe standing, premium, executive boxes, accessible).
- **Stands are made of sections (infrastructure slice 1b).** Each stand's seating is split by kind and tier: terraces, seated, safe standing, premium seats, executive boxes and accessible seating. Each kind costs its own to build and run, pays its own ticket price, and adds its own to the atmosphere (terraces are loudest, boxes quietest). Premium seats and boxes sell only to a small corporate market, so a stand full of boxes mostly stays empty. When you expand a stand you choose the kind of seating; boxes, premium and accessible seating come in smaller amounts. New worlds have terraced ends in the lower divisions, premium seats in every main stand and boxes higher up. Older saves keep their capacity as seated sections, tiers included.

### Changed

- **Saving no longer holds up the game while the file is written.** A save is built in memory first, which is the only part the game waits for (about 230 ms for a mid-season save on the reference machine, out of about 540 ms in all). The file is then written, checked and swapped in in the background while you play on. Until it is safely on disk, each command goes into the journals of both the old and the new save, so a save that fails loses nothing.
- While a match is live, other commands wait: Continue, saving and the other pages' buttons come back at full-time. You can still look at other pages.
- On match day, Continue first opens the match centre. Pressing it again there takes the result and carries on.
- **The licence is now proprietary (all rights reserved)** instead of MIT. The game may not be copied, modified, distributed or sold without permission.
- **The game window is rebuilt to "the mix"** (see the wiki's Game Screen Design). The top bar takes your club's kit colours, with a crest, your division and position, a strip of the next seven days (matches, deadlines and decisions marked), the date and balance, Save, and Continue with how many things need you and what comes next. Save and Continue never move.
- The sidebar groups every page by area: Today (Home, Inbox, Calendar), Team (Squad, Tactics, Staff), Club (Scouting, Transfers, Loans, Finances, Stadium, Board), Competition (Tables, Fixtures, Match centre) and You (Career and jobs, Saves). On windows narrower than 1,180 pixels it becomes an icon rail.
- Each page has its area's coloured icon, a title and breadcrumb, and pills for its views: inbox (all, needs you, unread), squad (by position, unavailable), tables (one per division), fixtures and calendar.
- Back and Forward work like a browser. Keyboard: Space continues, Ctrl+S saves, Alt+Left and Alt+Right go back and forward, and 1 to 9 open the first nine pages. Plain keys are ignored while you type.
- Inbox items show a tile for their category (match, transfers, contracts, board, staff, medical, finance, career) in their area's colour, and decisions show an amber mark.
- Selections and focus use the brand green instead of the system accent colour. The start screen uses the design system too.

- Staff wages are now paid for each person, plus running costs of 18% of projected revenue, replacing the flat 22% placeholder.
- The wage budget covers players, key staff and the manager.
- Player wages are priced against the division's current level, measured each pre-season, instead of a fixed figure per tier. A player who is average for the division earns its typical wage, so wages no longer climb as abilities drift upwards.
- Clubs in debt get a tighter wage budget: 10% lower, rising to 30% lower the deeper the debt.
- Free agents can be signed at any time, not only in the transfer window (AC-15). AI clubs still sign them only in the window.
- Free-agent signings now appear in the transfer history.
- The world hash now covers everything a save holds (names, potential, inbox contents, match events and more), so hashes printed by earlier builds differ.

[Unreleased]: https://github.com/giddy-elysium/build-me-a-team/commits/main
