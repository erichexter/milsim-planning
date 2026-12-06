# BLUFOR Planning on wolf-prime

Production layout from BUILD-PLAN section 2.1. **Nothing here is running yet.** The first release needs
Hex's explicit OK, and so does the tunnel change below.

| Piece | Value |
|---|---|
| Web + API | `planning-api` container, host network, `127.0.0.1:5186`, `MemoryMax` 1 GB, serves `/plan` |
| Database | `planning-pg` container (postgres:17-alpine), `127.0.0.1:5436`, its own volume and login |
| Files | `/home/eric/deploy/planning/state/files` (mounted at `/data/files`) |
| Secrets | `/home/eric/deploy/planning/planning.env`, chmod 600 (template: `planning.env.example`) |
| Tracking | server to server on `http://127.0.0.1:5199/me` (needs Tracking T0 deployed first) |
| Email | Resend, same account and sending domain as Tracking |

## First release (after Hex's OK)

1. Tracking T0 (`GET /me`) is deployed. Planning cannot sign anyone in without it.
2. Create `/home/eric/deploy/planning/planning.env` from `planning.env.example`; `chmod 600` it.
   `EmailCodes__HmacKey`: `openssl rand -base64 32`.
3. `deploy/wolf-prime/publish.sh --dry-run` (builds only), then `deploy/wolf-prime/publish.sh --hex-approved`.
4. Check `curl -s http://127.0.0.1:5186/plan/api/health` locally.
5. Only then the tunnel rule.

`publish.sh --hex-approved --rollback` restores the previous image. It does not roll the database back;
each release leaves a `pg_dump` in `/home/eric/deploy/planning/backups/`.

## The `/plan` tunnel rule (not applied)

Today `/plan` falls through to the Tracking API and answers 404. The `blufor-prod` ingress is replaced as a
whole by one `PUT` (airsoft-app `deploy/cloudflare/setup-tunnel.sh`), so the change must:

1. `GET` the live ingress config and save it for rollback.
2. Add exactly one rule **above** the catch-all:
   `{ "hostname": "blufor.hexception.com", "path": "^/plan(/|$)", "service": "http://localhost:5186" }`
3. Show the diff, `PUT` it, and right after curl `/airsoft`, `/airsoft-gw`, `/join`, `/meta` and `/plan`.
4. Do it on a weekday with no game.

## Where uploads live

Briefing attachments and map files are written by the API into `/data/files` inside the container, which
`compose.yml` binds from `$PLANNING_FILES_DIR` (default
`/home/eric/deploy/planning/state/files`).

**Two separate limits, and they do different jobs.**

The API enforces a quota per plan and per account (`Uploads:MaxBytesPerPlan`, default 500 MB;
`Uploads:MaxBytesPerAccount`, default 1 GB). Slots the server issued but nobody filled count against
those quotas, so a caller cannot reserve the space and fill it later; an hourly sweeper removes slots
that were never used, which is what stops an abandoned upload holding a plan's quota forever.

That is not a disk limit. It bounds what one plan or one account can hold, not what *everyone* can, so
the directory should sit on a filesystem of its own. The default path is on the root filesystem, which
also carries the OS, `/home`, the journal and BLUFOR Tracking's own `wwwroot/uploads` photos — filling
it takes live Tracking down with Planning. `publish.sh` prints a note when it notices that.

**`publish.sh` refuses to release** when the uploads directory sits on `/` or on `/data`. Not a warning:
`/` carries the operating system, `/home`, the journal and Tracking's own `wwwroot/uploads` photos, and
`/data` carries Tracking's Postgres. Filling either takes live Tracking down along with Planning, and a
note printed during a deploy is a note nobody reads.

The default is `/srv/blufor-planning/files`, which wants a filesystem of its own. Set
`PLANNING_FILES_DIR` in `planning.env` (or the publish environment) to put it elsewhere; `compose.yml`
binds the same variable, so the two cannot drift.

`publish.sh` creates the directory, gives it to the container's user with `sudo` (falling back to a
one-shot container), and then **proves it** by writing a file as uid 1654 and removing it again. It does
not trust `chown`'s exit code: `chown` run as `eric` against a root-owned path fails, and a release whose
uploads folder is unwritable used to go green with every upload broken.

**Why 1654.** The image runs as `USER app`, which is uid 1654:

```sh
docker run --rm --entrypoint id mcr.microsoft.com/dotnet/aspnet:10.0 app   # uid=1654(app) gid=1654(app)
```

A directory created by `eric` (uid 1000) is readable but not writable by that user, so every upload
returns 500. `publish.sh` chowns the default path on each release; a path you set yourself has to be
chowned once, as above.

## Limits on mail and files

Three storage limits, and they answer different questions:

| Setting | Default | Bounds |
|---|---|---|
| `Uploads:MaxBytesPerPlan` | 500 MB | what one plan holds |
| `Uploads:MaxBytesPerAccount` | 1 GB | what one account holds across its plans |
| `Uploads:MaxBytesTotal` | 20 GB | what **everybody** holds — the only one that is a disk limit |

Slots issued but not yet filled count against all three, so a caller cannot reserve space and fill it
later, and an hourly sweep removes slots nobody used after a day. Deleting a briefing attachment or a map
file now frees its bytes and its quota, so the advice in the "out of space" message actually works.

A confirmed email address is required before an upload link is issued at all.

**Announcements.** `Announcements:MaxPerPlanPerDay` (10) and `Announcements:MaxRecipientsPerPlanPerDay`
(2,000) bound a plan's mail; roster decision emails are capped separately at 200 a day.

A side with more players than the recipient cap could never send anything, and "try again tomorrow"
would be a lie. That case gets its own message, and the organizer can exempt the plan:

```sh
Announcements__UnlimitedRecipientPlanIds__0=<plan id>
```

Deliberately deployment configuration: a faction leader cannot grant it to themselves.

**The health check now proves it.** `GET /plan/api/health` writes a probe file into the uploads folder
and reads it back, and reports `"files": "ok"` or `"notWritable"`. A release whose uploads folder is not
writable now **fails** the publish check and is rolled back, instead of going green with every upload
broken — which is how this was missed in the first place.

## Backups

`backup.sh` takes a nightly `pg_dump` of `planning` and mirrors `/srv/blufor-planning/files` to the
NAS, keeping 14 daily dumps with a SHA-256 beside each. `restore-test.sh` restores the latest one
into a scratch container monthly and queries it, because a backup nobody has restored is not a
backup. Both run at `nice 19` with idle I/O, off peak.

**What they refuse to do.** A backup that writes a file, sets a fresh timestamp and contains nothing
is worse than no backup — it is a reason not to worry. So:

- `pg_dump | gzip` runs under `set -o pipefail`; without it a dead `pg_dump` still leaves a valid
  gzip archive of nothing.
- Every dump is checked before the checksum is written: valid gzip, at least five `CREATE TABLE`s,
  and an `Accounts` table. A dump of the wrong database passes everything weaker than that.
- A rejected dump is deleted and the run exits non-zero, so a bad night can never prune a good
  history — pruning happens only after the new dump has been verified.
- If the NAS is not mounted, it **refuses**. An unmounted mountpoint is still a directory: writing
  there fills the root disk and looks exactly like success until somebody goes looking on the NAS.
- The uploads mirror carries the same risk on the **source** side. `rsync --delete` is right for
  write-once attachments, but it means anything that empties `/srv/blufor-planning/files` empties
  the NAS copy the next night. So the source gets the same device check, the run refuses outright
  if the source is empty while the NAS copy is not, and deletions go to a dated `files-removed/`
  rather than nowhere.

The NAS on wolf-prime is the cifs mount at `/data/docker/volumes/hex-data/_data` — **not**
`/mnt/hex-data`, which does not exist there. That is the scripts' default; `PLANNING_NAS_DIR`
overrides it.

The units carry no `ConditionPathIsMountPoint`, on purpose: a failed condition marks a unit
**skipped** and the job **successful**, so the timer would fire, nothing would run, `OnFailure=`
would never trigger, and the backups would quietly stop for as long as the mount was away. The
mount check lives in the script, where it is a loud non-zero exit that reaches the alert.

### Installing (on wolf-prime, by hand — this is a host change)

```sh
mkdir -p ~/.config/systemd/user
cp deploy/wolf-prime/systemd/*.service deploy/wolf-prime/systemd/*.timer ~/.config/systemd/user/
systemctl --user daemon-reload
systemctl --user enable --now blufor-planning-backup.timer
systemctl --user enable --now blufor-planning-restore-test.timer
systemctl --user list-timers 'blufor-planning-*'
```

Set `PLANNING_BACKUP_ALERT_CMD` to whatever the fleet uses to shout; the scripts call it with one
argument, the failure message. Unset, a failure is a failed unit and a journal line, which
`OnFailure=` can act on. The scripts do not pick a notifier for you — a wrong guess there is an
alert nobody receives.

Run one by hand first, and read what it says:

```sh
deploy/wolf-prime/backup.sh            # take one now
deploy/wolf-prime/backup.sh --check    # verify the latest, change nothing
deploy/wolf-prime/restore-test.sh      # prove the latest actually restores
```
