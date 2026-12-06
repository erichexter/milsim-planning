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

To move the bytes onto the array, put this in `planning.env` (or the publish environment):

```sh
PLANNING_FILES_DIR=/data/blufor-planning/files
```

and create it once, owned by the container's user:

```sh
sudo mkdir -p /data/blufor-planning/files
sudo chown -R 1654:1654 /data/blufor-planning/files
```

**Why 1654.** The image runs as `USER app`, which is uid 1654:

```sh
docker run --rm --entrypoint id mcr.microsoft.com/dotnet/aspnet:10.0 app   # uid=1654(app) gid=1654(app)
```

A directory created by `eric` (uid 1000) is readable but not writable by that user, so every upload
returns 500. `publish.sh` chowns the default path on each release; a path you set yourself has to be
chowned once, as above.

**The health check now proves it.** `GET /plan/api/health` writes a probe file into the uploads folder
and reads it back, and reports `"files": "ok"` or `"notWritable"`. A release whose uploads folder is not
writable now **fails** the publish check and is rolled back, instead of going green with every upload
broken — which is how this was missed in the first place.

## Backups

Nightly (not installed yet): `pg_dump` of `planning` plus `state/files`, copied to the NAS next to Tracking's.
