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

### Changed

- Staff wages are now paid for each person, plus running costs of 18% of projected revenue, replacing the flat 22% placeholder.
- The wage budget covers players, key staff and the manager.
- Player wages are priced against the division's current level, measured each pre-season, instead of a fixed figure per tier. A player who is average for the division earns its typical wage, so wages no longer climb as abilities drift upwards.
- Clubs in debt get a tighter wage budget: 10% lower, rising to 30% lower the deeper the debt.

[Unreleased]: https://github.com/giddy-elysium/build-me-a-team/commits/main
