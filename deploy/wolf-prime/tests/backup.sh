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
-- The tables whose rows are uploads (#1387). The uploads guard counts these, not the NAS mirror.
CREATE TABLE "InfoSectionAttachments" ("Id" uuid PRIMARY KEY, "R2Key" text NOT NULL);
CREATE TABLE "MapResources" ("Id" uuid PRIMARY KEY, "R2Key" text);
CREATE TABLE "MapTraceLayers" ("Id" uuid PRIMARY KEY);
SQL

# set_rows ATTACHMENTS MAP_FILES TRACE_LAYERS MAP_LINKS: the uploads the database says exist. A map
# link (no R2Key) is a row with no file and must not count.
set_rows() {
  docker exec -i "$PG" psql -U planning -d planning -q -v ON_ERROR_STOP=1 <<SQL
TRUNCATE "InfoSectionAttachments", "MapResources", "MapTraceLayers";
INSERT INTO "InfoSectionAttachments" SELECT gen_random_uuid(), 'a' || g FROM generate_series(1, $1) g;
INSERT INTO "MapResources" SELECT gen_random_uuid(), 'm' || g FROM generate_series(1, $2) g;
INSERT INTO "MapTraceLayers" SELECT gen_random_uuid() FROM generate_series(1, $3) g;
INSERT INTO "MapResources" SELECT gen_random_uuid(), NULL FROM generate_series(1, $4) g;
SQL
}
(
# ── 8. The uploads guard asks the DATABASE, not the mirror (#1387) ─────────────────────────────
#
# 2026-12-09: the last upload was deleted on purpose. The disk had 0 files, the mirror had 1, and a
# guard that compared the disk with the mirror refused every night from 12-10 to 12-13. Each case
# below gets its own NAS and uploads folder, so no earlier case decides the result. They run FIRST,
# in a subshell, so a planted defect fails HERE rather than in an older check that happens to overlap,
# and so their folders and rows do not leak into the checks below.
case_dirs() {
  export PLANNING_NAS_DIR="$tmp/nas-$1" PLANNING_FILES_DIR="$tmp/files-$1"
  mkdir -p "$PLANNING_NAS_DIR/files" "$PLANNING_FILES_DIR"
}
put() { mkdir -p "$(dirname "$1")"; echo "$2" > "$1"; }
attic_count() { find "$PLANNING_NAS_DIR/files-removed" -type f 2>/dev/null | wc -l; }

# 8a. The 12-09 case: DB 0, disk 0, mirror 1. The backup completes and the file goes to the attic.
case_dirs a
set_rows 0 0 0 3   # three map links: rows, but no files
put "$PLANNING_FILES_DIR/.health/probe-x" 1   # the app's health probe is not an upload
put "$PLANNING_NAS_DIR/files/plans/p1/s1/u1/acceptance-brief.pdf" "deleted on 12-09"
# An attic from an earlier night. 8d checks that nothing ever empties it.
put "$PLANNING_NAS_DIR/files-removed/20261201T000000Z/plans/p0/s0/u0/older.pdf" "removed 12-01"
set +e
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8a.log" 2>&1
r=$?
set -e
[ "$r" = 0 ] || fail "8a: a legitimate delete of every upload must not stop the backup; exit $r: $(grep 'BACKUP FAILED' "$tmp/8a.log" | head -1)"
grep -q "backup complete" "$tmp/8a.log" || fail "8a: no 'backup complete' line"
grep -q "the database lists 0, the disk holds 0 files" "$tmp/8a.log" \
  || fail "8a: the guard did not count 0 rows and 0 files: $(grep 'uploads:' "$tmp/8a.log")"
[ -f "$PLANNING_NAS_DIR/files/plans/p1/s1/u1/acceptance-brief.pdf" ] && fail "8a: the deleted upload is still in the mirror"
pass "8a: DB 0, disk 0, mirror 1 completes, and the deleted file leaves the mirror"

# 8d. The file from 8a is in the attic, and the attic is never emptied: two more nights, and every
# attic file is still there.
found="$(find "$PLANNING_NAS_DIR/files-removed" -path '*/plans/p1/s1/u1/acceptance-brief.pdf' | wc -l)"
[ "$found" = 1 ] || fail "8d: the deleted upload is not in the attic (found $found)"
before="$(attic_count)"
[ "$before" = 2 ] || fail "8d setup: expected 2 attic files, found $before"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8d-2.log" 2>&1 || fail "8d: the second night failed: $(grep 'BACKUP FAILED' "$tmp/8d-2.log" | head -1)"
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8d-3.log" 2>&1 || fail "8d: the third night failed: $(grep 'BACKUP FAILED' "$tmp/8d-3.log" | head -1)"
[ "$(attic_count)" = "$before" ] || fail "8d: the attic went from $before to $(attic_count) files"
[ -f "$PLANNING_NAS_DIR/files-removed/20261201T000000Z/plans/p0/s0/u0/older.pdf" ] \
  || fail "8d: an older attic file was deleted"
grep -q "deleted on 12-09" "$(find "$PLANNING_NAS_DIR/files-removed" -name acceptance-brief.pdf | head -1)" \
  || fail "8d: the attic copy lost its content"
pass "8d: the deleted file is in the attic, and later backups keep every attic file ($before)"

# 8b. The disaster control: DB 5 (2 attachments, 2 map files, 1 trace layer), disk 0, mirror 5.
case_dirs b
set_rows 2 2 1 1
# Its own key ring, so this case can see whether the key step ran on a refused night.
export PLANNING_KEYS_DIR="$tmp/keys-b" PLANNING_KEYS_NAS_DIR="$tmp/keys-nas-b"
put "$PLANNING_KEYS_DIR/key-b.xml" '<key id="b"/>'
for i in 1 2 3 4 5; do put "$PLANNING_NAS_DIR/files/plans/p/r$i/u/f$i.pdf" "$i"; done
set +e
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8b.log" 2>&1
r=$?
set -e
[ "$r" = 5 ] || fail "8b: DB 5 and disk 0 must be refused with exit 5, got $r"
grep -q "the database lists 5 uploads but $PLANNING_FILES_DIR holds only 0 files" "$tmp/8b.log" \
  || fail "8b: the refusal does not say why: $(grep 'BACKUP FAILED' "$tmp/8b.log" | head -1)"
[ "$(find "$PLANNING_NAS_DIR/files" -type f | wc -l)" = 5 ] || fail "8b: THE MIRROR LOST FILES on a refused night"
[ -f "$tmp/keys-nas-b/key-b.xml" ] || fail "8b: a refused uploads step skipped the key ring copy (#1387)"
pass "8b: DB 5 and disk 0 is refused with a clear message, the mirror keeps 5, and the key ring is still copied"

# 8b2. Fail closed: when the count cannot be read, refuse. Without it a delete and a wipe look the same.
docker exec "$PG" psql -U planning -d planning -q -c 'ALTER TABLE "MapTraceLayers" RENAME TO "MapTraceLayersX"'
set +e
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8b2.log" 2>&1
r=$?
set -e
docker exec "$PG" psql -U planning -d planning -q -c 'ALTER TABLE "MapTraceLayersX" RENAME TO "MapTraceLayers"'
[ "$r" = 5 ] || fail "8b2: an unreadable upload count must be refused with exit 5, got $r"
grep -q "cannot read the count of uploads" "$tmp/8b2.log" || fail "8b2: wrong refusal: $(grep 'BACKUP FAILED' "$tmp/8b2.log" | head -1)"
pass "8b2: an unreadable upload count is refused"

# 8c. Normal: DB 3, disk 3, mirror 3. The backup completes and moves nothing to the attic.
case_dirs c
export PLANNING_KEYS_DIR="$tmp/keys" PLANNING_KEYS_NAS_DIR="$tmp/keys-nas-c"
set_rows 1 1 1 2
for i in 1 2 3; do
  put "$PLANNING_FILES_DIR/plans/p/r$i/u/f$i.pdf" "$i"
  put "$PLANNING_NAS_DIR/files/plans/p/r$i/u/f$i.pdf" "$i"
done
set +e
PLANNING_PG_CONTAINER="$PG" bash "$BACKUP" >"$tmp/8c.log" 2>&1
r=$?
set -e
[ "$r" = 0 ] || fail "8c: DB 3, disk 3, mirror 3 must complete; exit $r"
grep -q "the database lists 3, the disk holds 3 files" "$tmp/8c.log" \
  || fail "8c: wrong counts (a map link must not count): $(grep 'uploads:' "$tmp/8c.log")"
[ "$(find "$PLANNING_NAS_DIR/files" -type f | wc -l)" = 3 ] || fail "8c: the mirror does not hold 3 files"
[ "$(attic_count)" = 0 ] || fail "8c: a normal night moved files to the attic"
pass "8c: DB 3, disk 3, mirror 3 completes"
)

set_rows 1 0 0 0   # brief.pdf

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
grep -q "the uploads volume looks wiped or replaced" "$tmp/empty-src.log" \
  || fail "exit 5 came from the wrong guard; expected the wiped-uploads refusal, got: $(tail -1 "$tmp/empty-src.log")"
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

echo "backup: 19 checks passed"
