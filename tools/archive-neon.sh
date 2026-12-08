#!/usr/bin/env bash
# Archive the old Neon database to the NAS (#1314, part of #986).
#
#   printf '%s\n' "$CONN" | tools/archive-neon.sh      (or paste it when asked; the terminal does not echo)
#
# WHY STDIN ONLY. The connection string holds the password. An argument shows in `ps` and in shell
# history. An env var is inherited by every child and shows in /proc. A file in the repo gets
# committed. Stdin is none of these, so it is the only door, and the script refuses any argument
# rather than guess that one is a secret to ignore. The string never reaches the host's argv: the
# dump container reads it from its own stdin.
#
# WHY A CONTAINER FOR pg_dump. The host has no pg_dump, and a host client of the wrong major version
# refuses a newer server. postgres:17-alpine pins the version. It is the same image restore-test.sh
# uses, so a dump is read back by the same tool that wrote it.
#
# THIS DELETES NOTHING AT THE SOURCE. It only reads: pg_dump takes no write lock and issues no DROP.
# It also never overwrites or prunes an archive; each run writes a new stamped file.
#
# A DUMP THAT HAS NEVER BEEN RESTORED IS NOT AN ARCHIVE (see backup.sh). So the script restores the
# dump into a scratch container and prints the row count of every table. Compare that list with
# the live database before anyone retires Neon.
#
# Exit codes: 2 bad usage or bad input, 3 NAS not mounted, 4 the dump failed or is not credible,
# 5 the dump is kept but the restore check failed.
set -euo pipefail

IMAGE="${ARCHIVE_PG_IMAGE:-postgres:17-alpine}"
# Same cifs mount as backup.sh, in its own folder. NOT /mnt/hex-data, which does not exist on wolf-prime.
NAS="${ARCHIVE_NAS_DIR:-/data/docker/volumes/hex-data/_data/backups/neon-archive}"
# Only the tests set this: they put the source database on a private docker network.
NET="${ARCHIVE_DOCKER_NETWORK:-}"
netargs=(); [ -n "$NET" ] && netargs=(--network "$NET")

[ "$#" -eq 0 ] || { echo "usage: tools/archive-neon.sh < connection-string   (no arguments; the string goes on stdin)" >&2; exit 2; }

log() { printf '%s %s\n' "$(date -u +%H:%M:%SZ)" "$*"; }
die() { echo "ARCHIVE FAILED: $2" >&2; exit "$1"; }

# ── Read the connection string. Never echo it, never put it in a variable that is exported. ────
if [ -t 0 ]; then
  IFS= read -rsp "Neon connection string (hidden): " conn; echo >&2
else
  IFS= read -r conn || true
fi
case "$conn" in
  postgres://*|postgresql://*) ;;
  *) die 2 "stdin did not start with postgres:// or postgresql:// (the value is not shown)" ;;
esac

# ── The NAS must be a real mount, not an empty directory on the root disk (same test as backup.sh) ─
anchor="$NAS"
while [ ! -d "$anchor" ] && [ "$anchor" != "/" ]; do anchor="$(dirname "$anchor")"; done
if [ "${ARCHIVE_NAS_ALLOW_ROOTFS:-0}" != 1 ] && [ "$(stat -c %d "$anchor")" = "$(stat -c %d /)" ]; then
  die 3 "$NAS is on the root filesystem (nearest existing: $anchor), so the NAS is not mounted"
fi
mkdir -p "$NAS"

stamp="$(date -u +%Y%m%dT%H%M%SZ)"
final="$NAS/neon-$stamp.dump"
part="$final.partial"
[ ! -e "$final" ] || die 4 "$final already exists; refusing to overwrite an archive"

SCRATCH="neon-archive-restore-$$"
cleanup() { docker rm -f "$SCRATCH" >/dev/null 2>&1 || true; rm -f -- "$part"; }
trap cleanup EXIT

# ── 1. Dump. The shell inside the container reads the string from stdin and hands it to pg_dump. ──
# pipefail plus the checks below stop a dead pg_dump from leaving a valid-looking empty file.
log "dumping"
printf '%s\n' "$conn" | docker run --rm -i "${netargs[@]}" "$IMAGE" \
  sh -c 'IFS= read -r c && exec pg_dump -Fc --no-password "$c"' > "$part" \
  || die 4 "pg_dump failed (wrong string, host unreachable, or version mismatch)"
unset conn
[ -s "$part" ] || die 4 "the dump is empty"

# The custom format has a table of contents; reading it back proves the file is whole.
toc="$(docker run --rm -i "$IMAGE" pg_restore -l < "$part")" || die 4 "pg_restore cannot read the dump"
tabledata="$(printf '%s\n' "$toc" | grep -c ' TABLE DATA ' || true)"
log "dump readable: $(du -h "$part" | cut -f1), $tabledata tables with data"

mv -- "$part" "$final"
( cd "$NAS" && sha256sum "$(basename "$final")" > "$(basename "$final").sha256" )
( cd "$NAS" && sha256sum -c "$(basename "$final").sha256" >/dev/null ) || die 4 "checksum does not verify"
log "archived: $final"

# ── 2. Restore into a scratch container and count rows ───────────────────────────────────────────
docker run -d --rm --name "$SCRATCH" -e POSTGRES_USER=archive -e POSTGRES_PASSWORD=scratch -e POSTGRES_DB=archive "$IMAGE" >/dev/null
# Over TCP, twice in a row: the image runs a temporary server first, and a socket check
# answers from that one (same trap as restore-test.sh).
ok=0
for _ in $(seq 1 90); do
  if docker exec "$SCRATCH" pg_isready -h 127.0.0.1 -p 5432 -U archive -d archive >/dev/null 2>&1; then
    ok=$((ok + 1)); [ "$ok" -ge 2 ] && break
  else ok=0; fi
  sleep 1
done
[ "$ok" -ge 2 ] || die 5 "the scratch Postgres never became ready; the dump is kept at $final but not verified"

# No --exit-on-error: Neon dumps can name roles and extensions the scratch image lacks, and --no-owner
# covers the roles. Any error still fails the run below, because a partial restore is not proof.
docker exec -i "$SCRATCH" pg_restore -U archive -d archive --no-owner --no-privileges < "$final" \
  || die 5 "pg_restore reported errors; the dump is kept at $final but the restore is not proven"

# Exact counts, one query per table, run by psql itself so names are quoted correctly.
counts="$(docker exec -i "$SCRATCH" psql -U archive -d archive -tA -F ' ' <<'SQL'
select format('select %L, count(*) from %I.%I', schemaname || '.' || tablename, schemaname, tablename)
from pg_tables where schemaname not in ('pg_catalog', 'information_schema') order by 1
\gexec
SQL
)" || die 5 "counting rows failed; the dump is kept at $final"
tables="$(printf '%s\n' "$counts" | grep -c . || true)"
[ "$tables" -ge 1 ] || die 5 "the restored database has no tables; the dump is kept at $final but looks empty"
[ "$tables" -ge "$tabledata" ] || die 5 "restored $tables tables but the dump lists $tabledata with data"

log "restored row counts (table rows):"
printf '%s\n' "$counts" | sed 's/^/  /'
log "restore proven: $tables tables. Nothing was changed at the source."
