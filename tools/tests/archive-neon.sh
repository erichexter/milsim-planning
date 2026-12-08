#!/usr/bin/env bash
# #1314: tools/archive-neon.sh against a local scratch Postgres (the real run waits for Hex's Neon
# credential). Each check is about the script lying: a secret leaking, a dump that is not proven,
# a NAS that is not mounted, or the source being touched.
#
# Needs docker. It makes its own network, container and scratch folder and removes all three.
# Run it with nice: `nice -n 10 tools/tests/archive-neon.sh`.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
SCRIPT="$HERE/../archive-neon.sh"
tmp="$(mktemp -d)"
NET="archive-test-net-$$"
SRC="archive-test-src-$$"
EMPTY="archive-test-empty-$$"
SECRET="s3cretpw$$x"

cleanup() { docker rm -f "$SRC" "$EMPTY" >/dev/null 2>&1 || true; docker network rm "$NET" >/dev/null 2>&1 || true; rm -rf "$tmp"; }
trap cleanup EXIT
fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "  ok: $*"; }

export ARCHIVE_NAS_DIR="$tmp/nas"
export ARCHIVE_DOCKER_NETWORK="$NET"
export ARCHIVE_NAS_ALLOW_ROOTFS=1   # the scratch folder is on /; test 5 turns the guard back on
docker network create "$NET" >/dev/null

start_pg() {
  docker run -d --rm --name "$1" --network "$NET" -e POSTGRES_USER=src -e "POSTGRES_PASSWORD=$SECRET" -e POSTGRES_DB=src postgres:17-alpine >/dev/null
  local ok=0
  for _ in $(seq 1 120); do
    if docker exec "$1" pg_isready -h 127.0.0.1 -p 5432 -U src -d src >/dev/null 2>&1; then ok=$((ok + 1)); [ "$ok" -ge 2 ] && return 0; else ok=0; fi
    sleep 1
  done
  fail "$1 never became ready"
}
sql() { docker exec -i "$1" psql -U src -d src -q -tA "${@:2}"; }

start_pg "$SRC"; start_pg "$EMPTY"
sql "$SRC" <<'SQL'
CREATE TABLE "Accounts" ("Id" int PRIMARY KEY, "Email" text);
INSERT INTO "Accounts" SELECT i, 'a' || i FROM generate_series(1, 7) i;
CREATE TABLE "Plans" ("Id" int PRIMARY KEY);
INSERT INTO "Plans" SELECT i FROM generate_series(1, 3) i;
CREATE TABLE "Odd Name" ("Id" int);
INSERT INTO "Odd Name" SELECT i FROM generate_series(1, 2) i;
SQL
CONN="postgresql://src:$SECRET@$SRC:5432/src"
ECONN="postgresql://src:$SECRET@$EMPTY:5432/src"
snapshot() { sql "$SRC" -c 'select (select count(*) from "Accounts"), (select count(*) from "Plans"), (select count(*) from "Odd Name")'; }
before="$(snapshot)"

# 1. Happy path: a dump, a checksum that verifies, and the exact row counts.
out="$(printf '%s\n' "$CONN" | "$SCRIPT" 2>&1)" || fail "happy path exited non-zero: $out"
dumps=("$tmp"/nas/neon-*.dump)
[ -s "${dumps[0]}" ] || fail "no dump file"
( cd "$tmp/nas" && sha256sum -c "$(basename "${dumps[0]}").sha256" >/dev/null ) || fail "checksum file does not verify"
echo "$out" | grep -q 'public.Accounts 7' || fail "Accounts count missing or wrong: $out"
echo "$out" | grep -q 'public.Plans 3' || fail "Plans count missing or wrong: $out"
echo "$out" | grep -q 'public.Odd Name 2' || fail "a table name with a space was not counted: $out"
pass "dump written, checksum verifies, row counts printed"

# 2. The secret never appears in output, in the archive folder, or in the dump file name.
if echo "$out" | grep -q "$SECRET"; then fail "the password appeared in the output"; fi
if ls "$tmp/nas" | grep -q "$SECRET"; then fail "the password appeared in a file name"; fi
pass "password not in output or file names"

# 3. Nothing was deleted or changed at the source.
[ "$(snapshot)" = "$before" ] || fail "source row counts changed"
pass "source unchanged"

# 4. Arguments are refused. Even the real string as an argument must not work, and must write nothing.
rm -rf "$tmp/nas"
# Valid stdin too, so only the argument guard can stop it; with empty stdin the run would fail anyway.
set +e; printf '%s\n' "$CONN" | "$SCRIPT" "$CONN" >"$tmp/o" 2>&1; rc=$?; set -e
[ "$rc" = 2 ] || fail "argument was not refused (exit $rc)"
if grep -q "$SECRET" "$tmp/o"; then fail "refusal message echoed the password"; fi
[ ! -e "$tmp/nas" ] || [ -z "$(ls -A "$tmp/nas")" ] || fail "a file was written after a refused run"
pass "arguments refused"

# 5. Bad input: empty stdin, and a string that is not a postgres URL.
set +e; "$SCRIPT" </dev/null >/dev/null 2>&1; rc=$?; set -e
[ "$rc" = 2 ] || fail "empty stdin was not refused (exit $rc)"
set +e; printf 'not-a-url:%s\n' "$SECRET" | "$SCRIPT" >"$tmp/o" 2>&1; rc=$?; set -e
[ "$rc" = 2 ] || fail "a non-postgres string was not refused (exit $rc)"
if grep -q "$SECRET" "$tmp/o"; then fail "refusal message echoed the bad string"; fi
pass "empty and malformed stdin refused without echo"

# 6. A wrong password fails and leaves no file, not even a .partial.
set +e; printf 'postgresql://src:wrong@%s:5432/src\n' "$SRC" | "$SCRIPT" >/dev/null 2>&1; rc=$?; set -e
[ "$rc" = 4 ] || fail "bad credentials exited $rc, wanted 4"
[ -z "$(ls -A "$tmp/nas" 2>/dev/null)" ] || fail "a failed dump left files: $(ls "$tmp/nas")"
pass "failed dump leaves nothing behind"

# 7. A source with no tables is not an archive. The dump is valid, so it is kept, but the run fails.
set +e; printf '%s\n' "$ECONN" | "$SCRIPT" >"$tmp/o" 2>&1; rc=$?; set -e
[ "$rc" = 5 ] || fail "an empty database exited $rc, wanted 5: $(cat "$tmp/o")"
pass "an empty database fails the restore proof"

# 8. An unmounted NAS (root filesystem) is refused.
set +e; printf '%s\n' "$CONN" | ARCHIVE_NAS_ALLOW_ROOTFS=0 ARCHIVE_NAS_DIR="$tmp/nas2" "$SCRIPT" >/dev/null 2>&1; rc=$?; set -e
[ "$rc" = 3 ] || fail "NAS on rootfs exited $rc, wanted 3"
[ ! -e "$tmp/nas2" ] || fail "the script created a folder on the root disk"
pass "NAS on the root disk refused"

# 9. No scratch containers are left running.
left="$(docker ps -a --format '{{.Names}}' | grep -c '^neon-archive-restore-' || true)"
[ "$left" = 0 ] || fail "$left scratch containers left behind"
pass "scratch containers removed"

echo "all archive-neon checks passed"
