#!/usr/bin/env bash
# #1108: the nightly backup must refuse to lie.
#
# The failure this guards against is not "the backup crashed" -- that one announces itself. It is
# the backup that writes a file, sets a fresh timestamp, exits 0, and contains nothing. Every check
# here is about that: an empty dump, a dump of the wrong database, a NAS that is not mounted, and a
# bad night pruning a good history.
#
# Needs docker. It creates its own containers and its own scratch directory and removes both.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
BACKUP="$HERE/../backup.sh"
RESTORE="$HERE/../restore-test.sh"
tmp="$(mktemp -d)"
PG="planning-backup-test-$$"
EMPTY="planning-backup-empty-$$"

cleanup() { docker rm -f "$PG" "$EMPTY" >/dev/null 2>&1 || true; rm -rf "$tmp"; }
trap cleanup EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "  ok: $*"; }

export PLANNING_NAS_DIR="$tmp/nas"
export PLANNING_FILES_DIR="$tmp/files"
# The scratch dir is on the root filesystem here; on wolf-prime the NAS is not, which is the whole
# point of the guard. Without this the guard would (correctly) refuse and nothing else could run.
export PLANNING_NAS_ALLOW_ROOTFS=1
mkdir -p "$PLANNING_FILES_DIR"
echo "sample briefing" > "$PLANNING_FILES_DIR/brief.pdf"

start_pg() {
  local name="$1"
  docker run -d --rm --name "$name" \
    -e POSTGRES_USER=planning -e POSTGRES_PASSWORD=x -e POSTGRES_DB=planning postgres:17-alpine >/dev/null
  local ok=0
  for _ in $(seq 1 120); do
    if docker exec "$name" pg_isready -h 127.0.0.1 -p 5432 -U planning -d planning >/dev/null 2>&1; then
      ok=$((ok + 1)); [ "$ok" -ge 2 ] && return 0
    else ok=0; fi
    sleep 1
  done
  docker logs "$name" 2>&1 | tail -20 >&2
  fail "$name never became ready"
}

start_pg "$PG"
docker exec -i "$PG" psql -U planning -d planning -q <<'SQL'
CREATE TABLE "Accounts" ("Id" uuid PRIMARY KEY, "Email" text NOT NULL);
CREATE TABLE "FactionPlans" ("Id" uuid PRIMARY KEY, "EventName" text);
CREATE TABLE "Platoons" ("Id" int PRIMARY KEY);
CREATE TABLE "Squads" ("Id" int PRIMARY KEY);
CREATE TABLE "EventPlayers" ("Id" int PRIMARY KEY);
CREATE TABLE "__EFMigrationsHistory" ("MigrationId" text PRIMARY KEY, "ProductVersion" text);
INSERT INTO "__EFMigrationsHistory" VALUES ('20261206072529_McpToolCallAudit','10.0.0');
SQL

# ── 1. The happy path, and it must produce something that restores ─────────────────────────────
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
dumps="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | wc -l)"
[ "$dumps" = 1 ] || fail "expected one dump, found $dumps"
[ -f "$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz).sha256" ] || fail "no checksum written"
[ -f "$PLANNING_NAS_DIR/files/brief.pdf" ] || fail "uploads were not mirrored"
pass "a backup writes a dump, a checksum and the uploads"

PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" --check >/dev/null || fail "--check rejected a good backup"
pass "--check accepts a good backup"

bash "$RESTORE" >/dev/null || fail "the dump did not restore"
pass "the dump restores into a working database"

# ── 2. An empty database must be REFUSED, and must not displace a good backup ──────────────────
start_pg "$EMPTY"
before="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | wc -l)"
set +e
PLANNING_PG_CONTAINER="$EMPTY" bash "$BACKUP" >/dev/null 2>&1
code=$?
set -e
[ "$code" = 4 ] || fail "a dump of an empty database should exit 4, got $code"
after="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | wc -l)"
[ "$after" = "$before" ] || fail "the rejected dump was left behind ($before -> $after)"
pass "a dump that is not the Planning schema is refused and removed"

# ── 3. An empty and a truncated archive must fail the restore ──────────────────────────────────
: | gzip > "$tmp/empty.sql.gz"
set +e
bash "$RESTORE" "$tmp/empty.sql.gz" >/dev/null 2>&1; e=$?
head -c 200 "$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | head -1)" > "$tmp/trunc.sql.gz"
bash "$RESTORE" "$tmp/trunc.sql.gz" >/dev/null 2>&1; t=$?
set -e
[ "$e" != 0 ] || fail "an empty archive passed the restore test"
[ "$t" != 0 ] || fail "a truncated archive passed the restore test"
pass "empty and truncated archives fail the restore test ($e, $t)"

# ── 4. The NAS guard must fire when the NAS is not mounted ─────────────────────────────────────
set +e
PLANNING_PG_CONTAINER="$PG" PLANNING_NAS_ALLOW_ROOTFS=0 bash "$BACKUP" >/dev/null 2>&1
g=$?
set -e
[ "$g" = 3 ] || fail "an unmounted NAS should exit 3, got $g (the guard is not firing)"
pass "an unmounted NAS is refused rather than filling the local disk"

# ── 5. Retention keeps 14 and touches nothing else ─────────────────────────────────────────────
good="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | head -1)"
for i in $(seq 1 20); do cp "$good" "$PLANNING_NAS_DIR/db/planning-202611$(printf '%02d' "$i")T000000Z.sql.gz"; done
echo keep > "$PLANNING_NAS_DIR/db/IMPORTANT-manual-dump.sql.gz"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
kept="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | wc -l)"
[ "$kept" = 14 ] || fail "retention kept $kept, expected 14"
[ -f "$PLANNING_NAS_DIR/db/IMPORTANT-manual-dump.sql.gz" ] || fail "retention deleted a file that is not ours"
pass "retention keeps 14 and leaves other files alone"

echo "backup: 7 checks passed"
