#!/usr/bin/env bash
# Release BLUFOR Planning on wolf-prime (BUILD-PLAN 2.1). Modeled on Tracking's deploy/publish.sh:
# build from a clean `git archive`, keep current/previous, pg_dump before migrating, health check,
# automatic rollback on a failed check, and --rollback by hand.
#
#   deploy/wolf-prime/publish.sh --hex-approved [<git-ref>]   release <git-ref> (default: origin/master)
#   deploy/wolf-prime/publish.sh --hex-approved --rollback    go back to the previous release
#   deploy/wolf-prime/publish.sh --dry-run [<git-ref>]        build and check only; change nothing live
#
# Production deploys need Hex's explicit OK; --hex-approved is that acknowledgement, not a formality.
# Never on an event weekend. This script never touches the Cloudflare tunnel or any Tracking service.
set -euo pipefail

STATE=/home/eric/deploy/planning/state
BACKUPS=/home/eric/deploy/planning/backups
ENV_FILE=/home/eric/deploy/planning/planning.env
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
COMPOSE=(docker compose -f "$HERE/compose.yml" --env-file /dev/null)
HEALTH=http://127.0.0.1:5186/plan/api/health

approved=0; rollback=0; dry=0; ref=origin/master
for a in "$@"; do
  case "$a" in
    --hex-approved) approved=1 ;;
    --rollback) rollback=1 ;;
    --dry-run) dry=1 ;;
    -*) echo "unknown option $a" >&2; exit 2 ;;
    *) ref="$a" ;;
  esac
done

if [ "$dry" = 0 ] && [ "$approved" = 0 ]; then
  echo "Refusing: production releases need Hex's explicit OK. Re-run with --hex-approved once you have it." >&2
  exit 3
fi
[ -f "$ENV_FILE" ] || { echo "Missing $ENV_FILE (see planning.env.example)" >&2; exit 4; }
[ "$(stat -c %a "$ENV_FILE")" = 600 ] || { echo "$ENV_FILE must be chmod 600" >&2; exit 4; }
mkdir -p "$STATE/files" "$BACKUPS"

# ── Uploads folder: ownership and where it lives (M0 review M4 and B2) ────────────────────────────
#
# M4. The container runs as uid 1654 (`USER app` in the Dockerfile; confirmed with
#   docker run --rm --entrypoint id mcr.microsoft.com/dotnet/aspnet:10.0 app  ->  uid=1654(app)
# ). This directory is created by eric (uid 1000, mode 755), so without the chown below the API can
# read it and cannot write to it: every upload returns 500 while the release goes green, because the
# health check used not to touch the folder at all. It does now, so a missed chown fails the publish
# rather than shipping broken uploads.
FILES_UID="${PLANNING_FILES_UID:-1654}"
if [ "$(stat -c '%u' "$STATE/files")" != "$FILES_UID" ]; then
  echo "Giving $STATE/files to uid $FILES_UID (the container's user)."
  chown -R "$FILES_UID:$FILES_UID" "$STATE/files"
fi

# B2. Where the bytes land. The app caps each plan and each account, but a cap inside the app is not a
# disk limit: these files must not share a filesystem with the OS, /home, the journal and Tracking's own
# photos, because filling that takes live Tracking down with it. Set PLANNING_FILES_DIR to a path on a
# separate filesystem (the md0 array) and bind that in compose.yml.
#
# This WARNS rather than refuses: the quotas are in force either way, and refusing to deploy over a disk
# layout decision is not this script's call. Silence would be worse than either.
files_fs="$(df -P "$STATE/files" | awk 'NR==2 {print $6}')"
if [ "$files_fs" = "/" ]; then
  echo "NOTE: uploads at $STATE/files are on the ROOT filesystem ($files_fs)." >&2
  echo "      Per-plan and per-account quotas are enforced by the API, but a full root disk takes" >&2
  echo "      live Tracking down with it. See deploy/wolf-prime/README.md, 'Where uploads live'." >&2
fi

healthy() {
  for _ in $(seq 1 45); do
    if curl -fsS --max-time 2 "$HEALTH" >/dev/null 2>&1; then return 0; fi
    sleep 2
  done
  return 1
}

up() { # $1 = image tag
  PLANNING_ENV_FILE="$ENV_FILE" PLANNING_TAG="$1" "${COMPOSE[@]}" up -d planning-pg planning-api
}

if [ "$rollback" = 1 ]; then
  prev="$(cat "$STATE/previous" 2>/dev/null || true)"
  [ -n "$prev" ] || { echo "No previous release recorded." >&2; exit 5; }
  cur="$(cat "$STATE/current" 2>/dev/null || true)"
  echo "Rolling back $cur -> $prev (the database is not rolled back; restore a dump from $BACKUPS by hand if a migration must be undone)"
  up "$prev"
  healthy || { echo "Previous release is not healthy either. Look at: docker logs blufor-planning-planning-api-1" >&2; exit 6; }
  echo "$prev" > "$STATE/current"; echo "$cur" > "$STATE/previous"
  echo "Rolled back to $prev."
  exit 0
fi

# 1. Build from a clean tree of <ref>: nothing uncommitted can ship.
git -C "$REPO" fetch --quiet origin
sha="$(git -C "$REPO" rev-parse --short=12 "$ref^{commit}")"
src="$(mktemp -d)"; trap 'rm -rf "$src"' EXIT
git -C "$REPO" archive "$sha" | tar -x -C "$src"
docker build --quiet -t "blufor-planning:$sha" "$src" >/dev/null
echo "Built blufor-planning:$sha"
[ "$dry" = 1 ] && { echo "Dry run: built only."; exit 0; }

# 2. Database up, then a dump before any migration (only Planning uses this database).
PLANNING_ENV_FILE="$ENV_FILE" PLANNING_TAG="$sha" "${COMPOSE[@]}" up -d --wait planning-pg
dump="$BACKUPS/planning-$(date -u +%Y%m%dT%H%M%SZ)-before-$sha.sql.gz"
docker exec blufor-planning-planning-pg-1 pg_dump -U planning -d planning | gzip > "$dump"
echo "Backup: $dump"

# 3. Migrations, with the new image, before it serves traffic.
docker run --rm --network host --env-file "$ENV_FILE" -e ASPNETCORE_ENVIRONMENT=Production \
  -e Tracking__BaseUrl=http://127.0.0.1:5199 "blufor-planning:$sha" --migrate-only

# 4. Swap and check. A failed check puts the previous release back.
cur="$(cat "$STATE/current" 2>/dev/null || true)"
up "$sha"
if healthy; then
  [ -n "$cur" ] && [ "$cur" != "$sha" ] && echo "$cur" > "$STATE/previous"
  echo "$sha" > "$STATE/current"
  echo "Released $sha. Health: $(curl -fsS "$HEALTH")"
else
  echo "Health check failed for $sha." >&2
  if [ -n "$cur" ]; then up "$cur"; healthy && echo "Restored $cur." >&2; fi
  exit 7
fi
