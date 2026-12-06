#!/usr/bin/env bash
# Monthly: restore the latest Planning backup into a scratch container and prove it is a database
# (#1108).
#
# A backup you have never restored is not a backup. backup.sh checks that the dump is a valid gzip
# containing the Planning schema, which rules out the common silent failures -- but "the file looks
# right" and "this restores into a working database" are different claims, and only the second one
# matters at 2am during an incident.
#
# This touches nothing live: its own container, its own name, a port the kernel picks, and it is
# removed whether the test passes or fails.
#
# Exit codes: 2 bad option, 3 no backup found, 4 restore failed, 5 the restored database is wrong.
set -euo pipefail

# The cifs mount on wolf-prime, not /mnt/hex-data, which does not exist there.
NAS="${PLANNING_NAS_DIR:-/data/docker/volumes/hex-data/_data/backups/blufor-planning}"
IMAGE="${PLANNING_PG_IMAGE:-postgres:17-alpine}"
NAME="planning-restore-test-$$"
ALERT="${PLANNING_BACKUP_ALERT_CMD:-}"

log() { printf '%s %s\n' "$(date -u +%H:%M:%SZ)" "$*"; }
alert() { echo "RESTORE TEST FAILED: $1" >&2; [ -n "$ALERT" ] && $ALERT "BLUFOR Planning restore test failed on $(hostname): $1" || true; }

cleanup() { docker rm -f "$NAME" >/dev/null 2>&1 || true; }
trap cleanup EXIT

dump="${1:-}"
if [ -z "$dump" ]; then
  dump="$(ls -1t "$NAS"/db/planning-*.sql.gz 2>/dev/null | head -1 || true)"
fi
[ -n "$dump" ] && [ -f "$dump" ] || { alert "no backup found in $NAS/db"; exit 3; }
log "restoring $dump"

docker run -d --rm --name "$NAME" \
  -e POSTGRES_USER=planning -e POSTGRES_PASSWORD=restore-test -e POSTGRES_DB=planning \
  "$IMAGE" >/dev/null

# Wait over TCP inside the container, not the socket: the official image runs a temporary server
# for initdb first, and a socket check answers "accepting" from that one and then the real server
# restarts underneath whatever ran next.
ok=0
for _ in $(seq 1 90); do
  if docker exec "$NAME" pg_isready -h 127.0.0.1 -p 5432 -U planning -d planning >/dev/null 2>&1; then
    ok=$((ok + 1)); [ "$ok" -ge 2 ] && break
  else
    ok=0
  fi
  sleep 1
done
[ "$ok" -ge 2 ] || {
  alert "the scratch Postgres never became ready"
  docker logs "$NAME" 2>&1 | tail -30 >&2
  exit 4
}

gzip -dc "$dump" | docker exec -i "$NAME" psql -U planning -d planning -v ON_ERROR_STOP=1 >/dev/null \
  || { alert "psql refused the dump"; exit 4; }

# ── Now prove it is the Planning database, not merely a database ───────────────────────────────
q() { docker exec "$NAME" psql -U planning -d planning -tAc "$1"; }

tables="$(q "select count(*) from information_schema.tables where table_schema='public'")"
[ "$tables" -ge 5 ] || { alert "restored database has $tables public tables"; exit 5; }

for t in Accounts FactionPlans; do
  present="$(q "select count(*) from information_schema.tables where table_schema='public' and table_name='$t'")"
  [ "$present" = 1 ] || { alert "restored database has no \"$t\" table"; exit 5; }
done

# The migrations history has to be there, or the restored database cannot be migrated forward --
# which is the thing you need it to do after restoring it.
migrations="$(q "select count(*) from \"__EFMigrationsHistory\"" 2>/dev/null || echo 0)"
[ "$migrations" -ge 1 ] || { alert "restored database has no applied migrations recorded"; exit 5; }

log "restored: $tables tables, $migrations migrations applied"
log "restore test passed for $(basename "$dump")"
