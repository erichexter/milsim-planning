# M0 release gate review (#989)

- Date: 2026-12-08
- Reviewer: build lane E, a Claude session that did not build M0.
- Master at review: `44a552a`. Production: release `2c53ac7d0f12` (go-live, 2026-12-06).
- Method: read-only checks on wolf-prime, the issues, and the deploy files. Nothing was deployed. Production was not changed.

Earlier reviews of the M0 code (PRs #1101 and #1103) are in the #989 comments. Their blockers and majors are fixed. This review covers what was still open on the three hosting issues: #981, #982 and #986.

## Verdict

M0 is live, but the release gate is **not passed**. Four Majors are open. None is a Blocker for the current production. Each needs a release, a phone or Hex.

## Blockers

None.

## Major

### MA1. `publish.sh --rollback` was never tested (#981, BUILD-PLAN 6.3)

- Evidence: `/home/eric/deploy/planning/state/` holds only `current` (`2c53ac7d0f12`). There is no `previous` file, so `--rollback` would exit 5 (`deploy/wolf-prime/publish.sh:10`, `:142`).
- Why: production still runs the go-live release. It is 542 commits behind master. Rollback can only be tested after a second release.
- Fix: the next release, with Hex's OK, on a weekday with no game. Then run `publish.sh --hex-approved --rollback` and forward again. Paste the output on #981.
- Owner: Hex (OK to release), then Wolf.

### MA2. The Data Protection key ring is not on disk in production (#981, #1267)

- Evidence: the live container `blufor-planning-planning-api-1` has no `DataProtection__*` variable. Its only mount is `/data/files`. `/srv/blufor-planning/keys` does not exist.
- Risk: the key ring is in memory only. A restart makes every sealed sender token unreadable, and each sender must make a new token.
- Already fixed on master, not deployed: `deploy/wolf-prime/compose.yml:60` sets `DataProtection__KeysPath`, and `:72` binds the host folder (commit `81c2559`, 2026-12-07). `deploy/wolf-prime/publish.sh:108-121` creates the folder with owner uid 1654 and mode 700. `deploy/wolf-prime/backup.sh:24` and `:177-187` copy the keys to the NAS once the folder exists.
- Fix: the same next release as MA1. After it, check that health reports `keys: ok`. Then restart the container and check that a sealed token still opens.
- Owner: Hex (OK to release), then Wolf.

### MA3. The Neon database is not archived (#986)

- Evidence: #1329 merged only the script, `tools/archive-neon.sh`, tested on a scratch database. #1314 is still open. No comment or log reports a real run. This reviewer cannot list the NAS backups folder (permission denied), so absence on disk is not proven.
- Fix: Hex gives the Neon connection string through Wolf Drop, or a read-only Neon role. Then run the script and post the restore output on #986. Delete nothing in Azure.
- Owner: Hex (credential), then Wolf.

### MA4. The tunnel change is not fully proven (#982)

- Done: one rule added (tunnel config v2 to v3). The paths answered as before. Hex was told. Rollback files exist in `/home/eric/deploy/fieldcoord/tunnel-backups/` (`blufor-prod-config-20261206-before.json`, `-restore.json`, `-after.json`).
- Open: no session from the real 1.0.3 mobile app was tried after the change. It needs a phone.
- Open: airsoft-app PR #59 puts the `/plan` rule into `setup-tunnel.sh`. It is not merged, and airsoft-app#35 is open. Until it merges, a re-run of that script drops `/plan`.
- Owner: Hex or a tester (phone); airsoft-app reviewer (PR #59).

## Minor

### MI1. "Never on an event weekend" was not in the deploy README (#981)

- Evidence: only `deploy/wolf-prime/publish.sh:15` said it. `deploy/wolf-prime/README.md` did not.
- Fix: PR #1342 adds the rule to the README.

## Nits

None.

## Milestone issues

| Issue | State | What is left |
|---|---|---|
| #981 Hosting | Open | MA1, MA2; MI1 in PR #1342 |
| #982 Tunnel | Open | MA4 |
| #986 Neon archive | Open | MA3 |

The #981 nightly backup criterion is met. `blufor-planning-backup.service` last ran on 2026-12-08 09:20 UTC with `Result=success`. `blufor-planning-restore-test.service` last ran on 2026-12-07 11:58 UTC with `Result=success`. The health endpoint `127.0.0.1:5186/plan/api/health` answered 200.

## BUILD-PLAN 6.3 acceptance tests

| Test | Status |
|---|---|
| One session across `/airsoft` and `/plan`, sign-out on both | CI: `web/e2e/smoke.spec.ts:60`, `:76` |
| Two tabs refresh at once, both stay signed in | CI: `web/e2e/smoke.spec.ts:86` |
| Deleted Tracking account gets 401 within 60 s | CI: `AuthTests.cs:80` (`A_deleted_Tracking_account_gets_401_once_the_cache_expires`) |
| Tunnel paths unchanged | Done at go-live (#982 comment). One 1.0.3 app session is open (MA4). |
| CSP blocks an injected inline script | CI: `web/e2e/smoke.spec.ts:39` |
| `publish.sh --rollback` restores the previous release | Not tested (MA1) |

## Screenshots

M0 boards have shots in `design/2026-12/m0-screens/` at 1440 and 390 (M01, M02, DS1, DS2, A01-A04, O04, O05, X01). A spot check of A01, A04, O05 and X01 at 1440 against the board PNGs found no Blocker or Major. A full pass of every board at both widths is still open for this gate.

## Gate criteria (#989)

- [x] Reviewer is a different session from the M0 builders.
- [x] This file lists findings with issue IDs and file:line evidence.
- [ ] Every Major fixed or accepted by Hex: MA1 to MA4 are open.
- [ ] All milestone issues closed or moved with a reason: #981, #982 and #986 are open.
- [ ] Screenshots of every board at 1440 and 390 checked: spot check only.
- [ ] Tracking compat rules: not reviewed here. airsoft-app PR #59 is a script change, not an API change.
- [ ] BUILD-PLAN 6.3 tests all pass: the rollback test is open.
