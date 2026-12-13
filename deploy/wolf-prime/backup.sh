#!/usr/bin/env bash
# Nightly backup of BLUFOR Planning: the database and the uploads, to the NAS (#1108).
#
#   deploy/wolf-prime/backup.sh            take tonight's backup
#   deploy/wolf-prime/backup.sh --check    verify the latest backup and exit; change nothing
#
# A BACKUP THAT HAS NEVER BEEN RESTORED IS NOT A BACKUP, and one that is never verified is worse
# than none: it is a reason not to worry. So every run proves what it just wrote, before it prunes
# anything, and restore-test.sh proves monthly that a dump actually comes back as a database.
#
# The classic way this fails silently is `pg_dump | gzip > file`: if pg_dump dies, gzip still
# writes a perfectly valid archive of nothing, the file exists, the timestamp is fresh, and the
# first anyone knows is the day they need it. `set -o pipefail` plus the checks below are the
# whole point of this script.
#
# Exit codes: 2 bad option, 3 preconditions (NAS, container), 4 the dump failed or is not credible,
# 5 the uploads copy failed, 6 pruning refused. Anything non-zero fires the alert hook.
set -euo pipefail

PGC="${PLANNING_PG_CONTAINER:-blufor-planning-planning-pg-1}"
PGUSER="${PLANNING_PG_USER:-planning}"
PGDB="${PLANNING_PG_DB:-planning}"
FILES_DIR="${PLANNING_FILES_DIR:-/srv/blufor-planning/files}"
KEYS_DIR="${PLANNING_KEYS_DIR:-/srv/blufor-planning/keys}"
# The NAS is the cifs mount at /data/docker/volumes/hex-data/_data on wolf-prime -- NOT
# /mnt/hex-data, which does not exist there. A default that points at a path which is merely absent
# would be caught by the mount check below; one that points at a path which exists on the root disk
# would not, which is why the default names the real thing.
NAS="${PLANNING_NAS_DIR:-/data/docker/volumes/hex-data/_data/backups/blufor-planning}"
KEEP="${PLANNING_BACKUP_KEEP:-14}"
# The Data Protection key ring goes to its OWN folder, a sibling of $NAS and not inside it (M1c review B1).
# It is a secret: whoever holds both the database dump and the ring can open every sender's Tracking
# token. Keeping them in different places means a leaked database backup alone opens nothing.
NAS_KEYS="${PLANNING_KEYS_NAS_DIR:-$(dirname "$NAS")/blufor-planning-keys}"

# How to shout. Left as a hook rather than wired to one notifier: this script should not decide
# what the fleet uses, and a wrong guess here is an alert nobody receives. Unset means stderr,
# which systemd puts in the journal and OnFailure= can act on.
ALERT="${PLANNING_BACKUP_ALERT_CMD:-}"

check_only=0
for a in "$@"; do
  case "$a" in
    --check) check_only=1 ;;
    *) echo "unknown option $a" >&2; exit 2 ;;
  esac
done

stamp="$(date -u +%Y%m%dT%H%M%SZ)"
dump="$NAS/db/planning-$stamp.sql.gz"
log() { printf '%s %s\n' "$(date -u +%H:%M:%SZ)" "$*"; }

alert() {
  local msg="$1"
  echo "BACKUP FAILED: $msg" >&2
  [ -n "$ALERT" ] && $ALERT "BLUFOR Planning backup failed on $(hostname): $msg" || true
}
trap 'alert "line $LINENO exited $?"' ERR

# ── Preconditions ──────────────────────────────────────────────────────────────────────────────
#
# The NAS must be MOUNTED, not merely a path that exists. An unmounted mountpoint is still a
# directory: writing there fills the root disk and looks exactly like a successful backup until
# the day somebody looks for the files on the NAS and they were never there.
# THE DEVICE TEST, NOT `mountpoint`, and on the nearest ancestor that exists.
#
# My first version ran `mountpoint` on whatever `df` resolved $NAS to. `df` always resolves to
# SOMETHING, so an unmounted /mnt/hex-data resolved to / and the check passed with flying colours.
# A guard that cannot fail is worse than no guard: it reads as proof.
#
# And it has to work on the FIRST run, when $NAS does not exist yet -- which is the mistake this
# script's sibling made in #1106, and I made it again here before a test caught it. So: walk up to
# the nearest directory that does exist, test THAT, and only then create the rest. An unmounted
# NAS leaves the walk at /mnt or /, which is the root filesystem, which is the refusal.
anchor="$NAS"
while [ ! -d "$anchor" ] && [ "$anchor" != "/" ]; do anchor="$(dirname "$anchor")"; done

if [ "${PLANNING_NAS_ALLOW_ROOTFS:-0}" != 1 ] \
   && [ "$(stat -c %d "$anchor")" = "$(stat -c %d /)" ]; then
  alert "$NAS is on the root filesystem (nearest existing: $anchor), so the NAS is not mounted; refusing to fill the local disk with backups"
  exit 3
fi

mkdir -p "$NAS/db" "$NAS/files"

verify_dump() {
  local f="$1"
  [ -s "$f" ] || { alert "$f is empty"; return 1; }

  # Valid gzip. Catches a truncated write, which a size check alone does not.
  gzip -t "$f" 2>/dev/null || { alert "$f is not a valid gzip archive"; return 1; }

  # And it must look like THIS database. A dump of the wrong database, or of an empty one, is a
  # valid gzip of valid SQL and passes every check above.
  local tables
  tables="$(gzip -dc "$f" | grep -cE '^CREATE TABLE ' || true)"
  [ "$tables" -ge 5 ] || { alert "$f has only $tables CREATE TABLE statements; that is not the Planning schema"; return 1; }

  # grep -c, not grep -q: -q exits at the first match, gzip then dies of SIGPIPE, and pipefail turns that
  # into a failed check on a GOOD dump (false alarm 2026-12-09 15:51Z). -c reads the whole stream.
  accounts="$(gzip -dc "$f" | grep -c '"Accounts"' || true)"
  [ "${accounts:-0}" -ge 1 ] \
    || { alert "$f has no Accounts table; it is not the Planning database"; return 1; }

  log "dump verified: $(du -h "$f" | cut -f1), $tables tables"
}

if [ "$check_only" = 1 ]; then
  latest="$(ls -1t "$NAS"/db/planning-*.sql.gz 2>/dev/null | head -1 || true)"
  [ -n "$latest" ] || { alert "no backups in $NAS/db"; exit 4; }
  log "checking $latest"
  verify_dump "$latest" || exit 4
  sha256sum -c "$latest.sha256" >/dev/null || { alert "checksum mismatch on $latest"; exit 4; }
  log "checksum ok"
  exit 0
fi

# ── 1. The database ────────────────────────────────────────────────────────────────────────────
docker inspect -f '{{.State.Running}}' "$PGC" 2>/dev/null | grep -q true \
  || { alert "$PGC is not running"; exit 3; }

log "dumping $PGDB"
# pipefail is what makes this safe: without it, a dead pg_dump still leaves a valid empty archive.
docker exec "$PGC" pg_dump -U "$PGUSER" -d "$PGDB" | gzip > "$dump" \
  || { alert "pg_dump failed"; rm -f "$dump"; exit 4; }

verify_dump "$dump" || { rm -f "$dump"; exit 4; }
sha256sum "$dump" > "$dump.sha256"

# ── 2. The key ring ──────────────────────────────────────────────────────────────────────────────
#
# Without it every stored sender token is unreadable after a restore, and every scheduled send goes on
# hold. NO --delete, on purpose: an old key may still open an old token, so a key that vanished from the
# source must stay in the backup. Mode 700 because it is a secret. The folder holds nothing until the
# first sender token is sealed, so an empty source is normal and is not an error.
# BEFORE the uploads (#1387): the uploads guard can refuse, and from 2026-12-10 to 12-13 each refusal
# also skipped this step, so the key ring copy on the NAS went four days stale.
if [ -d "$KEYS_DIR" ]; then
  mkdir -p "$NAS_KEYS" && chmod 700 "$NAS_KEYS"
  # Never inside the database backup folder: that is the point of the separate place.
  case "$(realpath -m "$NAS_KEYS")/" in
    "$(realpath -m "$NAS")"/*) alert "$NAS_KEYS is inside $NAS; the key ring must be kept apart from the database dumps"; exit 5 ;;
  esac
  rsync -a --numeric-ids "$KEYS_DIR/" "$NAS_KEYS/" \
    || { alert "rsync of the key ring $KEYS_DIR failed"; exit 5; }
  chmod 700 "$NAS_KEYS"   # rsync -a copied the source folder's mode onto it
  # Read it back: every key file in the source must now be in the copy.
  missing="$(cd "$KEYS_DIR" && find . -type f ! -name '.probe*' ! -name '.publish-probe' | while read -r f; do [ -f "$NAS_KEYS/$f" ] || echo "$f"; done)"
  [ -z "$missing" ] || { alert "the key ring copy is missing: $missing"; exit 5; }
  log "key ring mirrored to $NAS_KEYS ($(find "$NAS_KEYS" -type f | wc -l) files)"
else
  log "no key folder at $KEYS_DIR; skipping"
fi

# ── 2b. The uploads ───────────────────────────────────────────────────────────────────────────────
#
# Mirrored rather than snapshotted: these are write-once attachments, and fourteen copies of the
# same briefing PDFs would fill the NAS to protect against nothing. --delete is deliberate but
# narrow: it only ever removes something from the MIRROR that is gone from the source.
# A MIRROR PROPAGATES DELETION, which makes the source as dangerous as the destination.
#
# --delete is right for write-once attachments -- fourteen copies of the same briefing PDFs would
# fill the NAS to protect against nothing. But it means anything that empties $FILES_DIR empties
# the NAS copy the next night: an unmounted volume leaving an empty directory on /, or a mistaken
# delete nobody noticed. The NAS-side trap applies to the source, so the source gets the same
# guards (Wolf's review of #1122).
if [ -d "$FILES_DIR" ]; then
  # Same device test as the NAS: uploads live on their own filesystem, and publish.sh already
  # refuses to release if they are on /. An unmounted volume is an empty directory on the root
  # disk, which rsync would read as "every file was deleted".
  if [ "${PLANNING_FILES_ALLOW_ROOTFS:-0}" != 1 ] \
     && [ "$(stat -c %d "$FILES_DIR")" = "$(stat -c %d /)" ]; then
    alert "$FILES_DIR is on the root filesystem, so the uploads volume is not mounted; refusing to mirror an empty directory over the NAS copy"
    exit 5
  fi

  # And the check that catches everything else: the DATABASE says these uploads exist, and the disk
  # does not have them. That is a wiped or swapped volume, and mirroring it would empty the NAS copy.
  #
  # Compare against the database, NOT against the NAS mirror (#1387). The mirror only says what WAS
  # there. On 2026-12-09 the last upload (a test briefing PDF) was deleted on purpose; the disk had 0,
  # the mirror had 1, and a mirror-based guard refused every night from 12-10 to 12-13 -- four nights of
  # failed backups for a correct delete. When the database ALSO says 0, the deletes are real: mirror
  # them, and the --backup-dir below keeps every removed file in the attic.
  #
  # One row is at least one file: an attachment or a map file is one file, a trace layer is a source
  # plus images and tiles. "Far fewer" is fewer than half, not "one short": a map row gets its key
  # when the upload slot is issued, before the bytes arrive, so an abandoned upload is a row with no
  # file. One stray row must not stop the backup; a wiped disk is far below half.
  #
  # Fail closed: if the count cannot be read, nothing can tell a delete from a wipe.
  db_files="$(docker exec "$PGC" psql -U "$PGUSER" -d "$PGDB" -tAq -v ON_ERROR_STOP=1 -c '
    SELECT (SELECT count(*) FROM "InfoSectionAttachments")
         + (SELECT count(*) FROM "MapResources" WHERE "R2Key" IS NOT NULL)
         + (SELECT count(*) FROM "MapTraceLayers");' 2>/dev/null | tr -d '[:space:]' || true)"
  case "$db_files" in
    ''|*[!0-9]*) alert "cannot read the count of uploads from the database ($PGDB in $PGC); refusing to mirror, because a delete and a wiped disk look the same without it"; exit 5 ;;
  esac
  # The app's health probe and publish.sh's probe are not uploads.
  disk_files="$(find "$FILES_DIR" -type f ! -path "$FILES_DIR/.health/*" ! -name '.publish-probe' 2>/dev/null | wc -l)"
  log "uploads: the database lists $db_files, the disk holds $disk_files files"
  if [ "$db_files" -gt 0 ] && [ $((disk_files * 2)) -lt "$db_files" ]; then
    alert "the database lists $db_files uploads but $FILES_DIR holds only $disk_files files; the uploads volume looks wiped or replaced; refusing to mirror it over the NAS copy"
    exit 5
  fi

  # Deletions go somewhere recoverable rather than nowhere. If the guards above are ever wrong,
  # this is the difference between a bad night and a lost briefing. The attic is never pruned: this
  # script only ever removes tonight's folder, and only when it is empty.
  attic="$NAS/files-removed/$stamp"
  log "mirroring uploads"
  rsync -a --delete --numeric-ids --backup --backup-dir="$attic" "$FILES_DIR/" "$NAS/files/" \
    || { alert "rsync of $FILES_DIR failed"; exit 5; }
  # An empty attic is the normal case; do not leave a directory per night for nothing.
  rmdir "$attic" 2>/dev/null || log "removed files kept in $attic"
  log "uploads mirrored: $(du -sh "$NAS/files" | cut -f1)"
else
  log "no uploads directory at $FILES_DIR; skipping"
fi

# ── 3. Retention ───────────────────────────────────────────────────────────────────────────────
#
# Only after the new backup has been verified, so a bad night can never prune a good history. The
# pattern is exact and the directory is ours: this deletes planning-<stamp>.sql.gz and its checksum
# in $NAS/db, nothing else, and never follows a symlink out of there.
total="$(ls -1 "$NAS"/db/planning-*.sql.gz 2>/dev/null | wc -l)"
if [ "$total" -gt "$KEEP" ]; then
  log "pruning $((total - KEEP)) of $total, keeping $KEEP"
  ls -1t "$NAS"/db/planning-*.sql.gz | tail -n +$((KEEP + 1)) | while read -r old; do
    case "$old" in
      "$NAS"/db/planning-*.sql.gz) rm -f -- "$old" "$old.sha256"; log "pruned $(basename "$old")" ;;
      *) alert "refusing to prune unexpected path: $old"; exit 6 ;;
    esac
  done
fi

log "backup complete: $dump"
