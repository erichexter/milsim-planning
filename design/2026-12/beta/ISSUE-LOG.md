# Beta issue log

One real faction plans and sends a side during the beta. This file records every problem, in date order.
M2 fixes the issues in this log first (BUILD-PLAN.md, section 6.1). The go/no-go review (#1078) reads it.

Source: [BUILD-PLAN.md](../BUILD-PLAN.md) section 6.1 (Beta row) and section 7 (Risk 6).

## How to write an entry

- Add new entries at the END of "Entries". Keep date order. Use the date in UTC (`YYYY-MM-DD`).
- One entry for each problem. Do not edit an old entry. Add a new entry that says "Update to #N".
- Use STE (simple sentences, 25 words or fewer). Do not put a secret, a player email or a token in this file.
- Give each entry a number (`B-001`, `B-002`, ...), a severity, a source and a status.

| Field | Values |
|---|---|
| Severity | `blocker` (the leader cannot send), `major` (a workaround exists), `minor` (cosmetic or slow) |
| Source | `leader` (the faction leader), `player`, `watch` (a check below), `agent` (Wolf or a lane) |
| Status | `open`, `fixed in #PR`, `wont-fix (reason)`, `moved to M2` |

Link each `open` entry to a GitHub issue. A `blocker` entry stops the go/no-go until it is fixed.

## Watches

Run each watch on the schedule below. Write one entry in "Entries" when a watch shows a problem.
Write a "Watch reading" line (see below) on the days a number is due, even when nothing is wrong.

### W1. Old builds among the side's players (`ClientTraffic`)

Why: players on app builds 1.0.1 to 1.0.3 never show the Event briefing (BUILD-PLAN.md, section 4,
"Players on old apps"; Risk 2). The first order tells them to update. This watch shows how many have not.

How:

1. Take the roster of the beta side (the player emails or Tracking user ids for that side).
2. Read Tracking's `ClientTraffic` rows for those users. Take the newest row for each user.
3. Count the users whose newest app build is older than 1.0.4. Count the users with no row as "unknown".
4. Write a "Watch reading" line. Include `old`, `unknown`, `current` and the side size.

When:

- Once each day while the side is recruiting.
- Once on the day before the game, and a last time on the morning of the game. **The count must be in
  this log before game day** (acceptance criterion of #1077).

Limit: Planning has no code that reads `ClientTraffic` today. Tracking owns the table. Until Tracking exposes a
read for it, an agent with access to the Tracking database runs the query by hand and pastes only the counts.
Do not paste user rows into this file. If the table does not hold the app build, write `unknown` and log a
`major` entry. G01 shows the same count in Planning once Tracking exposes it.

### W2. Memory and disk on wolf-prime (Risk 6)

Why: Planning shares wolf-prime with CI runners and live services. On 2026-12-05, 53 GB of 62 GB RAM was in
use. The `planning-api` container has `MemoryMax` 1 GB (`deploy/wolf-prime/README.md`).

How: the Wolf heartbeat runs these two checks each hour and records the result.

```bash
awk '/MemTotal|MemAvailable/{printf "%s %d GB\n",$1,$2/1048576}' /proc/meminfo
df -h / | tail -1
```

Thresholds:

| Reading | Action |
|---|---|
| `MemAvailable` below 12 GB | Lanes stop builds and test runs (existing lane rule). Add a `watch` entry. |
| `MemAvailable` below 6 GB | Add a `major` entry. Tell Hex. Check `planning-api` memory with `docker stats --no-stream`. |
| Root disk above 85% used | Add a `major` entry. Clean old CI workspaces first. Do not delete Planning backups. |
| `planning-api` above 800 MB | Add a `minor` entry. Above `MemoryMax` the kernel restarts it, so check for restarts. |

On game day, Planning is quiet: no deploys, no migrations, no builds on wolf-prime from 06:00 until the game ends.

## On-call notes

For the person or agent on call during the beta (Wolf, unless Hex says otherwise).

- **Who to tell.** Wolf tells Hex for a `blocker`. Wolf fixes a `major` or `minor` entry through the normal lane flow.
- **Is Planning up?** `curl -fsS https://<planning host>/plan/` must return 200. Tracking and Planning run on
  the same box (Risk 10), so a Tracking outage often shows here first. The 60-second sign-in cache rides out a
  short Tracking restart.
- **Roll back.** `deploy/wolf-prime/publish.sh --rollback` restores the previous image. Do this first when a
  deploy causes the problem. Then write the entry.
- **Restore.** `deploy/wolf-prime/backup.sh` and `restore-test.sh` cover the database. Do not restore over live data
  without Hex.
- **Do not touch Tracking.** Tracking has no staging server (Risk 4). Only Hex approves a Tracking deploy.
- **Send problems.** A half-built send is a `blocker`. Do not retry a send by hand. The send job keeps the Tracking id
  for each step, so a retry from the app is safe.
- **Contact with the faction leader.** Take every report from the leader as an entry the same day, even a small one.

## Watch readings

Add one line for each reading, newest at the end.

| Date (UTC) | Watch | Reading | By |
|---|---|---|---|
| 2026-12-08 | W2 | MemAvailable 35 GB of 62 GB. Root disk 53% used (320 GB of 639 GB). | lane-c |

## Entries

### B-000 · 2026-12-08 · log opened
- Severity: none. Source: agent. Status: n/a.
- The beta has not started. This entry shows the format. The first real entry is B-001.
- No faction is chosen yet (BUILD-PLAN.md section 8, question 1, is open). W1 has no side to count until one is chosen.
