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

# 2026-12-09: `gzip -dc | grep -q` under pipefail fails at random on a GOOD dump: grep -q exits at the
# first match, gzip dies of SIGPIPE (141), and the check reports "no Accounts table". Reproduced 3 of 5
# runs on a real 8 KB production dump. A small test dump rarely shows it, so check the source instead.
if grep -nE 'gzip -dc[^|]*\|[[:space:]]*grep -q' "$BACKUP" "$RESTORE"; then
  fail "a gzip -dc | grep -q pipeline is back; under pipefail it fails at random (SIGPIPE). Use grep -c."
fi
pass "no gzip -dc | grep -q pipeline (SIGPIPE false alarm)"

export PLANNING_NAS_DIR="$tmp/nas"
export PLANNING_FILES_DIR="$tmp/files"
# The scratch dir is on the root filesystem here; on wolf-prime the NAS is not, which is the whole
# point of the guard. Without this the guard would (correctly) refuse and nothing else could run.
export PLANNING_NAS_ALLOW_ROOTFS=1
# Same for the uploads source: the scratch dir is on / here, and on wolf-prime the uploads are on
# their own volume. Test 5b turns this back off to prove the guard fires.
export PLANNING_FILES_ALLOW_ROOTFS=1
mkdir -p "$PLANNING_FILES_DIR"
export PLANNING_KEYS_DIR="$tmp/keys"
mkdir -p "$PLANNING_KEYS_DIR"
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

# ── 5. The uploads mirror must not propagate a source wipe ─────────────────────────────────────
#
# Wolf's review of #1122: --delete makes the NAS copy a mirror, so anything that empties the source
# empties the backup the next night. The source needs the same guards as the destination.
[ -f "$PLANNING_NAS_DIR/files/brief.pdf" ] || fail "setup: the NAS copy should already have brief.pdf"

mv "$PLANNING_FILES_DIR/brief.pdf" "$tmp/brief.held"     # the source is now empty
set +e
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/empty-src.log" 2>&1
w=$?
set -e
[ "$w" = 5 ] || fail "an empty source against a non-empty NAS copy should exit 5, got $w"
# Which guard fired matters: both exit 5, and a device-guard refusal here would mean the
# empty-source check was never reached and is untested.
grep -q "is empty but the NAS copy is not" "$tmp/empty-src.log" \
  || fail "exit 5 came from the wrong guard; expected the empty-source refusal, got: $(tail -1 "$tmp/empty-src.log")"
[ -f "$PLANNING_NAS_DIR/files/brief.pdf" ] || fail "THE BACKUP OF THE UPLOADS WAS DELETED by an empty source"
pass "an empty uploads directory is refused instead of wiping the NAS copy"
mv "$tmp/brief.held" "$PLANNING_FILES_DIR/brief.pdf"

# 5b. And the device guard, which catches the case the count check cannot: an unmounted volume
# that still has something in it from before it was mounted over.
set +e
PLANNING_PG_CONTAINER="$PG" PLANNING_FILES_ALLOW_ROOTFS=0 bash "$BACKUP" >"$tmp/rootfs-src.log" 2>&1
d=$?
set -e
[ "$d" = 5 ] || fail "uploads on the root filesystem should exit 5, got $d"
grep -q "uploads volume is not mounted" "$tmp/rootfs-src.log" \
  || fail "exit 5 came from the wrong guard; expected the unmounted-source refusal"
pass "uploads on the root filesystem are refused rather than mirrored"

# A genuine deletion still has to reach the mirror -- the guard must not freeze it -- but the
# removed file goes somewhere recoverable.
echo "retired" > "$PLANNING_FILES_DIR/old-map.pdf"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
[ -f "$PLANNING_NAS_DIR/files/old-map.pdf" ] || fail "a new upload did not reach the mirror"
rm "$PLANNING_FILES_DIR/old-map.pdf"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
[ -f "$PLANNING_NAS_DIR/files/old-map.pdf" ] && fail "a deleted upload was not removed from the mirror"
found="$(find "$PLANNING_NAS_DIR/files-removed" -name old-map.pdf 2>/dev/null | head -1)"
[ -n "$found" ] || fail "the removed upload was not kept in files-removed/"
pass "a real deletion reaches the mirror, and the removed file is kept in files-removed/"

# ── 6. Retention keeps 14 and touches nothing else ─────────────────────────────────────────────
good="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | head -1)"
for i in $(seq 1 20); do cp "$good" "$PLANNING_NAS_DIR/db/planning-202611$(printf '%02d' "$i")T000000Z.sql.gz"; done
echo keep > "$PLANNING_NAS_DIR/db/IMPORTANT-manual-dump.sql.gz"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
kept="$(ls -1 "$PLANNING_NAS_DIR"/db/planning-*.sql.gz | wc -l)"
[ "$kept" = 14 ] || fail "retention kept $kept, expected 14"
[ -f "$PLANNING_NAS_DIR/db/IMPORTANT-manual-dump.sql.gz" ] || fail "retention deleted a file that is not ours"
pass "retention keeps 14 and leaves other files alone"

# ── 7. The key ring is backed up, apart from the database dumps (#1267) ───────────────────────
echo '<key id="old"/>' > "$PLANNING_KEYS_DIR/key-old.xml"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
KEYS_NAS="$tmp/blufor-planning-keys"
[ -f "$KEYS_NAS/key-old.xml" ] || fail "the key ring was not copied to $KEYS_NAS"
# Apart: nothing of the ring is inside the folder that holds the dumps.
[ -z "$(find "$PLANNING_NAS_DIR" -name 'key-*.xml')" ] || fail "a key file is inside the database backup folder"
[ "$(stat -c %a "$KEYS_NAS")" = 700 ] || fail "the key backup folder is not mode 700"
pass "the key ring is copied to its own folder, mode 700, outside the dump folder"

# A key that vanished from the source stays in the backup: an old key may still open an old token.
rm "$PLANNING_KEYS_DIR/key-old.xml"
echo '<key id="new"/>' > "$PLANNING_KEYS_DIR/key-new.xml"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >/dev/null
[ -f "$KEYS_NAS/key-old.xml" ] || fail "a key removed from the source was removed from the backup"
[ -f "$KEYS_NAS/key-new.xml" ] || fail "a new key did not reach the backup"
pass "a removed key stays in the backup and a new key is added"

# The refusal: a key backup place inside the dump folder must fail, and must say why.
set +e
PLANNING_PG_CONTAINER="$PG" PLANNING_KEYS_NAS_DIR="$PLANNING_NAS_DIR/db/keys" bash "$BACKUP" >"$tmp/keys-inside.log" 2>&1
k=$?
set -e
[ "$k" = 5 ] || fail "a key backup inside the dump folder should exit 5, got $k"
grep -q "kept apart from the database dumps" "$tmp/keys-inside.log" || fail "exit 5 came from the wrong guard: $(tail -1 "$tmp/keys-inside.log")"
pass "a key backup folder inside the dump folder is refused"

echo "backup: 13 checks passed"
