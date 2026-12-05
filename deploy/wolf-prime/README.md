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

## Backups

Nightly (not installed yet): `pg_dump` of `planning` plus `state/files`, copied to the NAS next to Tracking's.
