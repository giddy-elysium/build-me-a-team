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

[Unreleased]: https://github.com/giddy-elysium/build-me-a-team/commits/main
