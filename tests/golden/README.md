# Golden saves

Saves written by earlier versions of the game. Every build must load each of them (see `GoldenSaveTests`), so a change to
the save format that forgets a migration fails CI.

| File | Made by | Save format | What it holds |
|---|---|---|---|
| `v1-s3c.db` | `main` after S3c (four stands per club) | 1 | A new world, seed 5, 1 July 2026 |
| `v1-m6a.db` | The M6a build (corners, tiers, roofs, still format 1) | 1 | A new world, seed 5, 1 July 2026 |
| `v2-infra-1a.db` | Infrastructure slice 1a (migrations, change log) | 2 | A new world, seed 5, 1 July 2026 |

Add a file here whenever the save format version goes up, made by the last build of the old version:
`clubhouse-headless save --seasons 0 --seed 5 --out tests/golden/v<N>-<slice>.db`, and a row in the test.
