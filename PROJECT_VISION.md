# Project Vision

> A living statement of what Clubhouse is for and where it is heading. It describes ambition and direction, not requirements. Detailed design, rules, plans and decisions live in the [wiki](https://github.com/giddy-elysium/build-me-a-team/wiki); setup lives in the [README](README.md); what has shipped lives in the [changelog](CHANGELOG.md).

## 1. Project overview

Clubhouse (working title) is an original, single-player, illustrated football club management and tycoon game for the Windows desktop. You run and build the whole club — the first team, recruitment, staff, money, the stadium and the land around it — answering to a board that sets your budget and can sack you. When it does, your career carries on in the same living world.

The experience it aims for: the feeling of being responsible for a real institution over many seasons, where every decision leaves a visible mark and the world keeps moving whether or not you are in a job.

## 2. Product vision

Over time Clubhouse should become a deep, modern-scale football management world:

- **From one nation to many.** It starts with one fictional nation and three divisions. It is meant to grow to dozens of nations, thousands of clubs and hundreds of thousands of people, with cups, play-offs and continental competitions.
- **From a squad to an institution.** Beyond picking the team, the club is something you build over decades: its ground, training campus, academy, estate, finances, identity and history.
- **A career, not a save file.** One manager's story across clubs, sackings and comebacks, inside a world with its own memory.

## 3. Target audience

Two audiences, equally important:

- **Football management fans:** players of deep football management games who enjoy systems, numbers and long careers.
- **Tycoon fans:** players who like to build and plan, drawn by the stadium, the estate and the facilities as much as by the football.

And within both:

- Both hands-on micro-managers and players who prefer to delegate most departments and make the big calls.

What they should get: decisions that matter, feedback they can understand, a fast pace when they want it, and a club that feels like *theirs*.

## 4. Core product pillars

These come from the design brief and the decisions made so far. New work should strengthen at least one and weaken none.

1. **Consequences you can see.** Every decision shows up somewhere readable: a report, a table row, an inbox message, a line of commentary, a change on the ground.
2. **Manage everything or delegate almost everything.** Both styles are first-class. Delegates act within limits you set and explain what they did.
3. **A persistent world.** Every club is simulated and keeps its history, money and people across seasons and across your job changes.
4. **An honest board.** Expectations fit the club's circumstances; feedback is specific; dismissal is explained.
5. **Fast.** Continue feels instant; a season can be simulated in seconds.
6. **Trustworthy careers.** Saves don't get lost or broken by updates, and the same save plus the same actions always gives the same world.
7. **Original.** Fictional names, clubs, sponsors and competitions throughout.
8. **Build the whole club.** The football and the club-building carry equal weight. The ground, the facilities, the estate, and above all the club's heritage and culture are its beating heart, not a side game.

## 5. Product differentiation

What makes, or could make, Clubhouse distinctive:

- **The whole club, not only the team.** Stadium parts, facilities, an estate you buy plot by plot, buildings that run as businesses, ground rules per division, and (proposed) heritage and legacy systems.
- **Delegation as a real play style,** with visible quality differences between good and poor staff.
- **Explained outcomes.** The board, delegates and supporters (proposed) give reasons, not just verdicts.
- **A world that outlives your job,** with re-employment in the same world as a core loop.
- **Reproducibility.** Every action is journalled and replayable, which makes the game unusually robust and debuggable.
- **Illustrated places on top of deep systems.** Grounds, campuses and the estate are being drawn from the simulation's own data, so the picture always matches the numbers.

## 6. User experience and design ambition

- **Illustrated, not text-based.** The game is shown in pictures wherever a picture helps: the ground, the campuses, the estate, the calendar. Data stays clear and readable alongside them.
- **Clarity first.** Calm, legible data screens that scale to large worlds; every page within a few clicks; time always visible.
- **One learnable visual language.** A shared design system (tokens, icons, area colours), amber reserved for "needs you", the club's own kit colours in the frame.
- **Pictures that help decisions.** Illustration and interaction should make planning easier and more satisfying (seeing a stand rise, choosing where to build) and never hide information or slow the game down.
- **Respect the player's time.** Continue says what it will stop for; low-importance delegated items never interrupt; news is grouped rather than spammed.
- **Keyboard and mouse,** full screen by default, built to be localised later.

The ambition is a polished, distinctive look, not a fixed visual standard; art direction is chosen from visual concepts and can change.

## 7. Current product direction

| State | Areas |
|---|---|
| **Implemented** (on `main`) | Daily world simulation with match engine and derived commentary and stats; league tables, promotion and relegation; staff, delegation and inbox; board confidence, dismissal and re-employment; transfers, loans and scouting; SQLite saves with autosaves, recovery, command journal and replay; desktop app with Home, calendar, club screens and a live match centre; stadium with corners, tiers and roofs |
| **Under development** (feature branches, not yet released) | Infrastructure: stadium sections and facilities, wear and repair, ground rules, the estate and land market, training ground and academy; Grounds and Calendar 2.0: illustrated grounds and estate, an interactive calendar, a project lifecycle with staged payments, estate buildings and businesses, masterplans and season history |
| **Proposed / experimental** | Heritage and legacy (identity, naming rights, museum, legends, supporters, events); construction contractors, financing and relocation; AI clubs building at the same depth as the player; alternative art looks for the ground |
| **Future opportunities** | A first installable release (M1) with balance for a whole career; department depth (training, medical, commercial, board meetings); scale foundations; cups and play-offs; a multi-nation world and database import |

Milestone contents and acceptance criteria: [Milestones](https://github.com/giddy-elysium/build-me-a-team/wiki/Milestones-and-Acceptance-Criteria).

## 8. Innovation and experimentation

The project is exploratory. Experiments, redesigns, new systems and changes of direction are welcome, including ones that replace work already built. Nothing in the current implementation is permanent just because it exists: screens, rules, balance and art have all been reworked before and will be again.

Good experiments are easy to judge: they can be tried in a playable slice, shown visually where it helps, and kept or dropped on their merits. A few foundations are expensive to reverse (the determinism contract, the daily tick, save compatibility, ID scheme — see [Assumptions and Decisions](https://github.com/giddy-elysium/build-me-a-team/wiki/Assumptions-and-Decisions)); changing them is allowed, but it deserves a deliberate decision and a migration plan.

## 9. Product boundaries

Outcomes that would undermine the intended experience:

- **Depth without readability.** Systems whose effects the player cannot see or understand.
- **Busywork.** Features that add clicks, interruptions or notifications without adding meaningful decisions.
- **Designs that only work at today's size.** Anything that would not survive a world of many nations and hundreds of thousands of people.
- **Lost or broken careers.** Updates that make existing saves unloadable, or a simulation that gives different results from the same inputs.
- **A slow Continue,** whether from simulation cost or heavy visuals.
- **Imbalance that breaks the career.** Economies that only inflate, or one system (such as estate income) that makes the football irrelevant.
- **Real-world or copied identity.** Licensed names, real clubs or people, or recreating another game's look or content.

## 10. Evolution of the vision

This is a living document. Update it when a significant product decision changes the game's identity, audience, pillars or direction — not for individual features. Record the detail of such decisions in the wiki and keep this page short.

### Decisions by the project owner (December 2026)

1. **Illustrated, not text-based.** The original "text-first" brief no longer applies.
2. **Football manager and club tycoon, equally.** Infrastructure, the estate and heritage matter as much as the football; heritage and culture are the heart of the club.
3. **Audience:** football management fans and tycoon fans (section 3).
4. **Platform:** Windows only.
5. **Release and business model:** proprietary for now, with no commercial plan yet. Selling it later stays possible, and scope can change then.
6. **Order of work:** expected to change often. Milestone order is a guide, not a commitment.
7. **Data:** fictional only for now, to stay clear of copyright and licensing. Real-world databases could be reconsidered later.

### Open questions for the project owner

- Is the first release aimed at a small group of testers or a public audience?
