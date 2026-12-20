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

What `ClientTraffic` holds (checked 2026-12-09): one row for each UTC day, method, route pattern, client build and
status, with a request count. It has **no user column**, by design (Tracking `services/FieldCoord.Api/ClientTraffic.cs`).
So this watch counts **requests and builds, not players**. A count per player needs Tracking work
(erichexter/airsoft-app#77, entry B-002).

How (until airsoft-app#77 ships):

1. Run `python3 ~/.wolf/workspace-main/scripts/client-traffic-check.py --report` on wolf-prime. It reads the table
   with a read-only transaction and prints one "Watch reading" row.
2. Paste that row into "Watch readings". It holds requests from old builds (1.0.1 to 1.0.3 and the pre-header
   `ios-legacy` and `android-legacy` clients), requests from 1.0.4 and later, and the old share.
3. When the old share today is above 0, the first order's "update the app" line is still needed.

How (after airsoft-app#77 ships): count the side's rostered players by build class (`old`, `current`, `unknown`).
Write the counts and the side size.

Alerts: the Wolf heartbeat runs the same script each hour (`scripts/health-check.ps1`). It fails when the newest
`ClientTraffic` row is more than 30 minutes old. That means the API is down or its counter stopped. It also fails
when 10 or more 5xx responses come in today and yesterday (UTC). A low count of app requests alone is not an alert: beta traffic is
too low and too bursty.

When:

- Once each day while the side is recruiting.
- Once on the day before the game, and a last time on the morning of the game. **The count must be in
  this log before game day** (acceptance criterion of #1077).

Limit: Planning has no code that reads `ClientTraffic`. Tracking owns the table. Paste only counts into this
file, never user rows. G01 shows the count in Planning after airsoft-app#77.

### W2. Memory and disk on wolf-prime (Risk 6)

Why: Planning shares wolf-prime with CI runners and live services. On 2026-12-05, 53 GB of 62 GB RAM was in
use. The `planning-api` container has `MemoryMax` 1 GB (`deploy/wolf-prime/README.md`).

How: the Wolf heartbeat runs `tests/test_planning_capacity.py` (memory and `planning-api`) and
`tests/test_root_disk_free.py` (disk) each hour from `scripts/health-check.ps1` in the Wolf workspace. A failed
check shows in the heartbeat. To read the numbers by hand:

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

### W3. Public web pages load their code (`/airsoft/` and `/plan/`)

Why: from 2026-12-08 21:32 CT to 2026-12-09 about 09:45 CT (about 13 h), Tracking web was blank in production
(entry B-001). Every monitor read only `index.html`, which returned 200. The JavaScript files returned 404.

How: the Wolf heartbeat runs `scripts/web-assets-check.py` each hour. It reads each public `index.html` and finds
each `.js` and `.css` file. It fails when a file is outside the app's base path or does not return 200. It also
fails when a `.js` or `.css` request returns an HTML page. By hand:
`python3 ~/.wolf/workspace-main/scripts/web-assets-check.py`.

## On-call notes

For the person or agent on call during the beta (Wolf, unless Hex says otherwise). These notes link the
deploy docs. They do not copy them. Read the linked section before you act.

**Who to tell**

- Hex: every `blocker`, and every production deploy or rollback that is not automatic. Only Hex approves a
  production deploy (Planning or Tracking). Tell Hex before you change a live route.
- Wolf fixes `major` and `minor` entries through the normal lane flow.
- Smiley: heavy builds and test runs (lane rule), not production.
- The faction leader: take every report as an entry on the same day, even a small one.

**See health**

- Wolf heartbeat: `scripts/health-check.ps1` runs each hour. Watches W1, W2 and W3 are in its gate list.
- Uptime Kuma on wolf-prime watches the public Tracking URLs.
- By hand: `curl -fsS https://blufor.hexception.com/plan/` must return 200. Then run the W3 command, because
  a 200 on the page does not prove that the page loads (B-001).
- Tracking and Planning run on the same box (Risk 10). A Tracking outage often shows in Planning first. The
  60-second sign-in cache rides out a short Tracking restart.

**Read logs**

- Tracking API: `journalctl --namespace=fieldcoord -u fieldcoord-api` (30-day retention; see airsoft-app
  `deploy/README.md`, "Logs").
- Planning: `docker compose -p blufor-planning logs --since 1h planning-api` (container `planning-api`; see
  [deploy/wolf-prime/README.md](../../../deploy/wolf-prime/README.md)).

**Roll back** (do this first when a deploy causes the problem; then write the entry)

- Planning: `deploy/wolf-prime/publish.sh --hex-approved --rollback`. It restores the previous image in about
  8.5 s (drilled 2026-12-09). It does not roll the database back. See the README, "First release".
- Tracking API and gateway: airsoft-app `deploy/publish.sh --rollback`. It points `current` back at the
  previous release and restarts both units. Migrations are a separate step (airsoft-app `deploy/README.md`).
- Tracking web: deploy only with `scripts/tracking-web-deploy.sh` in the Wolf workspace. It builds with base
  `/airsoft/`, refuses a bad `index.html`, checks each public asset, and puts the old files back when a check
  fails. Each run keeps the old files in `~/deploy/fieldcoord/web-backups/dist-old-<stamp>/`. To go back by
  hand, copy one of those folders back with `rsync -a --delete` (the script's restore step).
- Never use `npm run build` alone for Tracking web. It builds with base `/` and the page goes blank (B-001).

**Backups and restore**

- Planning: `deploy/wolf-prime/backup.sh` (nightly dump, 14 days, NAS) and `restore-test.sh` (monthly restore
  into a scratch container). See the README, "Backups".
- Tracking: `scripts/fieldcoord-backup.sh` in the Wolf workspace, daily at 03:50 Central. See airsoft-app
  `deploy/README.md`, "Backups", for the restore steps.
- Do not restore over live data without Hex.

**Rules for the beta**

- Tracking has no staging server (Risk 4). Only Hex approves a Tracking deploy.
- A half-built send is a `blocker`. Do not retry a send by hand. The send job keeps the Tracking id for each
  step, so a retry from the app is safe.
- Game day: no deploys, no migrations and no builds on wolf-prime from 06:00 until the game ends.

## Watch readings

Add one line for each reading, newest at the end.

| Date (UTC) | Watch | Reading | By |
|---|---|---|---|
| 2026-12-08 | W2 | MemAvailable 35 GB of 62 GB. Root disk 53% used (320 GB of 639 GB). | lane-c |
| 2026-12-09 | W1 | Requests, not players. Last 7 d: old builds 16,834 (12 builds), 1.0.4+ 1,850, old share 90%. Today: old 339, 1.0.4+ 1,850. 5xx today and yesterday: 0. No side chosen yet. | lane-w |
| 2026-12-09 | W2 | MemAvailable 44 GB of 62 GB. `planning-api` 120 MB, 0 restarts. | lane-w |
| 2026-12-09 | W3 | `/airsoft/` 2 assets 200; `/plan/` 3 assets 200. | lane-w |

## Entries

### B-000 · 2026-12-08 · log opened
- Severity: none. Source: agent. Status: n/a.
- The beta has not started. This entry shows the format. The first real entry is B-001.
- No faction is chosen yet (BUILD-PLAN.md section 8, question 1, is open). W1 has no side to count until one is chosen.

### B-001 · 2026-12-09 · Tracking web blank for about 13 h
- Severity: blocker (in production; the beta has not started). Source: agent. Status: fixed (Wolf, 2026-12-09).
- From 2026-12-08 21:32 CT to 2026-12-09 about 09:45 CT, `https://blufor.hexception.com/airsoft/` showed a blank page.
- Cause: a deploy ran `npm run build`, which builds with base `/`. The page asked for `/assets/*.js`, which returned 404.
- No monitor saw it, because each one read only `index.html` (200).
- Fix: Wolf rebuilt with base `/airsoft/`. Tracking web now deploys only through `scripts/tracking-web-deploy.sh`.
- Watch W3 now checks each public asset each hour. It was proved against the broken `index.html` from this incident.

### B-002 · 2026-12-09 · W1 cannot count players
- Severity: major (a workaround exists). Source: watch. Status: open, erichexter/airsoft-app#77.
- `ClientTraffic` has no user column, so W1 counts requests for each build, not players.
- Workaround: W1 reports the old-build request count and share. The first order tells every player to update.
- Fix: airsoft-app#77 stores the last build for each user. G01 then shows the count for each player.
