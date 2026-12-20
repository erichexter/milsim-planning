#!/usr/bin/env bash
# Release BLUFOR Planning on wolf-prime (BUILD-PLAN 2.1). Modeled on Tracking's deploy/publish.sh:
# build from a clean `git archive`, keep current/previous, pg_dump before migrating, health check,
# automatic rollback on a failed check, and --rollback by hand.
#
#   deploy/wolf-prime/publish.sh --hex-approved [<git-ref>]   release <git-ref> (default: origin/master)
#   deploy/wolf-prime/publish.sh --hex-approved --rollback    go back to the previous release
#   deploy/wolf-prime/publish.sh --dry-run [<git-ref>]        build and check only; change nothing live
#
# Exit codes: 2 bad option, 3 not approved, 4 env file, 5 no previous release, 6 previous release
# unhealthy, 7 health check failed (previous put back), 8 and 10 REFUSED before anything changed, 9 the
# release IS LIVE but could not be recorded -- 8 and 9 are opposites and worth keeping apart.
#
# Production deploys need Hex's explicit OK; --hex-approved is that acknowledgement, not a formality.
# Never on an event weekend. This script never touches the Cloudflare tunnel or any Tracking service.
set -euo pipefail

# Overridable so this script can be exercised against a scratch directory (#1106). The defaults are
# what wolf-prime uses; nothing on the host needs to set these.
STATE="${PLANNING_STATE_DIR:-/home/eric/deploy/planning/state}"
BACKUPS="${PLANNING_BACKUPS_DIR:-/home/eric/deploy/planning/backups}"
ENV_FILE="${PLANNING_ENV_FILE_PATH:-/home/eric/deploy/planning/planning.env}"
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
# BOTH of them (#1106).
#
# Only $BACKUPS was created here. On the first release the API came up healthy and the script then
# died writing "$STATE/current", because nothing had ever made that directory -- so the release was
# LIVE and --rollback had nothing to go back to. The failure lands at the very end, after the
# dangerous part has already succeeded, which is the worst place to put it.
mkdir -p "$STATE" "$BACKUPS"

# ── The send needs its two store links (M1c review B1, #1267) ──────────────────────────────────────
# Refused with exit 10 (nothing changed, like 8) while sending is on and a link is missing. See
# check-send-settings.sh. A rollback is never blocked by it: going back must always work.
if [ "$rollback" = 0 ]; then
  "$HERE/check-send-settings.sh" "$ENV_FILE" || exit $?
fi

# ── The deleted-account feed needs its key (#1127) ─────────────────────────────────────────────────
# Refused with exit 11 (nothing changed, like 8 and 10). Without the key, an account deleted in BLUFOR
# Tracking keeps its Planning data, and the API says so only once, at start. See check-account-feed.sh.
# A rollback is never blocked by it.
if [ "$rollback" = 0 ]; then
  "$HERE/check-account-feed.sh" "$ENV_FILE" || exit $?
fi

# ── Where uploads live, and who owns them (B2 narrowed, M4) ───────────────────────────────────────
#
# The directory is whatever compose will bind, which is PLANNING_FILES_DIR -- NOT the state folder.
# Checking the default while the deployment used something else was checking a path nothing writes to.
FILES_DIR="${PLANNING_FILES_DIR:-/srv/blufor-planning/files}"
FILES_UID="${PLANNING_FILES_UID:-1654}"

mkdir -p "$FILES_DIR" 2>/dev/null || sudo mkdir -p "$FILES_DIR"

# REFUSED, not warned about. The app caps each plan, each account and the deployment as a whole, but a
# cap inside the app is not a disk limit, and these two filesystems are not ours to fill:
#   /      the operating system, /home, the journal and Tracking's own wwwroot/uploads photos
#   /data  Tracking's Postgres
# Filling either takes live Tracking down with Planning, so this stops the release instead of printing
# a note nobody reads. Give the files a filesystem of their own; see README, "Where uploads live".
files_fs="$(df -P "$FILES_DIR" | awk 'NR==2 {print $6}')"
case "$files_fs" in
  /|/data)
    echo "Refusing to release: uploads at $FILES_DIR are on $files_fs." >&2
    echo "  / carries the OS, /home, the journal and Tracking's photos; /data carries Tracking's" >&2
    echo "  database. A full disk there takes live Tracking down with Planning." >&2
    echo "  Point PLANNING_FILES_DIR at a filesystem of its own (README, 'Where uploads live')." >&2
    exit 8
    ;;
esac

# The container runs as uid 1654 (`USER app` in the Dockerfile; confirmed with
#   docker run --rm --entrypoint id mcr.microsoft.com/dotnet/aspnet:10.0 app  ->  uid=1654(app)
# ). A directory made by eric (uid 1000) is readable and NOT writable by that user, so every upload
# returns 500 while the release goes green -- which is exactly what happened, because the health check
# did not touch the folder. It does now, so a missed chown fails the publish instead.
#
# chown needs root, and eric's own chown of a root-owned path fails. sudo first (eric has passwordless
# sudo here); a one-shot container second, for a host where that is not true.
if [ "$(stat -c '%u' "$FILES_DIR")" != "$FILES_UID" ]; then
  echo "Giving $FILES_DIR to uid $FILES_UID (the container's user)."
  sudo chown -R "$FILES_UID:$FILES_UID" "$FILES_DIR" \
    || docker run --rm -v "$FILES_DIR:/d" alpine chown -R "$FILES_UID:$FILES_UID" /d \
    || { echo "Could not give $FILES_DIR to uid $FILES_UID; uploads would fail." >&2; exit 8; }
fi

# And prove it, rather than trusting the chown's exit code: write as that uid and read it back.
docker run --rm -u "$FILES_UID:$FILES_UID" -v "$FILES_DIR:/d" alpine \
  sh -c 'touch /d/.publish-probe && rm -f /d/.publish-probe' \
  || { echo "uid $FILES_UID still cannot write to $FILES_DIR." >&2; exit 8; }

# ── The key ring folder (M1c review B1, #1267) ────────────────────────────────────────────────────
#
# compose binds this folder to /data/keys, and DataProtection__KeysPath points there. It must survive
# every release, because the container is recreated each time and a ring inside it would be lost, which
# leaves every stored sender token unreadable. Same owner and same proof as the uploads: the container
# runs as uid 1654. The mode is 700: the ring is a secret.
KEYS_DIR="${PLANNING_KEYS_DIR:-/srv/blufor-planning/keys}"
mkdir -p "$KEYS_DIR" 2>/dev/null || sudo mkdir -p "$KEYS_DIR"
if [ "$(stat -c '%u' "$KEYS_DIR")" != "$FILES_UID" ]; then
  echo "Giving $KEYS_DIR to uid $FILES_UID (the container's user)."
  sudo chown -R "$FILES_UID:$FILES_UID" "$KEYS_DIR" \
    || docker run --rm -v "$KEYS_DIR:/d" alpine chown -R "$FILES_UID:$FILES_UID" /d \
    || { echo "Could not give $KEYS_DIR to uid $FILES_UID; sealing a sender token would fail." >&2; exit 8; }
fi
chmod 700 "$KEYS_DIR" 2>/dev/null || sudo chmod 700 "$KEYS_DIR" \
  || { echo "Could not set $KEYS_DIR to mode 700." >&2; exit 8; }
docker run --rm -u "$FILES_UID:$FILES_UID" -v "$KEYS_DIR:/d" alpine \
  sh -c 'touch /d/.publish-probe && rm -f /d/.publish-probe' \
  || { echo "uid $FILES_UID cannot write to $KEYS_DIR." >&2; exit 8; }

export PLANNING_FILES_DIR="$FILES_DIR"
export PLANNING_KEYS_DIR="$KEYS_DIR"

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
# The web build installs a private package (@erichexter/map-editor, #1046). The token reaches the build as a
# BuildKit secret, never as an argument or in a layer. Export NODE_AUTH_TOKEN (read:packages) first.
[ -n "${NODE_AUTH_TOKEN:-}" ] || { echo "NODE_AUTH_TOKEN is not set. The web build needs a token with read:packages to install @erichexter/map-editor." >&2; exit 8; }
docker build --quiet --secret id=node_auth_token,env=NODE_AUTH_TOKEN -t "blufor-planning:$sha" "$src" >/dev/null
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

  # Read it back. The release is already serving by this point, so a state file that did not get
  # written leaves the deployment live with no way back -- and the only sign would be --rollback
  # failing later, at the moment somebody actually needs it. Say so now, and say what to do.
  recorded="$(cat "$STATE/current" 2>/dev/null || true)"
  if [ "$recorded" != "$sha" ]; then
    echo "RELEASED $sha, but could not record it in $STATE/current (read back: '${recorded:-nothing}')." >&2
    echo "The new version IS live. --rollback will not work until that file says $sha." >&2
    echo "Fix by hand:  echo $sha > $STATE/current" >&2
    # 9, not 8. Every other 8 in this script means "refused, nothing happened" -- uploads on the
    # wrong filesystem, a directory the container cannot write. This one means the opposite: the
    # release IS serving. Anything keying on 8 would read this as "no change" and be exactly wrong.
    exit 9
  fi

  echo "Released $sha. Health: $(curl -fsS "$HEALTH")"
else
  echo "Health check failed for $sha." >&2
  if [ -n "$cur" ]; then up "$cur"; healthy && echo "Restored $cur." >&2; fi
  exit 7
fi
