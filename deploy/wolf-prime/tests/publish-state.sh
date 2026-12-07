#!/usr/bin/env bash
# #1106: a first release on a clean box must create state/, and must not leave a live release
# with no rollback pointer.
#
# WHY THIS IS A SCRIPT AND NOT A COMMENT. The bug was one missing word in a mkdir, it survived
# review, and it only showed itself on the FIRST release -- the one run where there is no state
# directory yet, and the one run nobody can repeat afterwards. A test that re-creates "clean box"
# is the only way to have that run more than once.
#
# It never deploys. It exercises the part of publish.sh that prepares directories, against a
# scratch PLANNING_STATE_DIR, and then checks the live-release path separately by reading the
# script rather than running it.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
SCRIPT="$HERE/../publish.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "  ok: $*"; }

# ── 1. A clean box: neither directory exists ───────────────────────────────────────────────────
state="$tmp/state"
backups="$tmp/backups"
env_file="$tmp/planning.env"
: > "$env_file"; chmod 600 "$env_file"

[ -d "$state" ] && fail "the scratch state dir should not exist yet"

# Run publish.sh far enough to do its setup, then stop. --dry-run needs no approval and changes
# nothing live; it exits after building, long after the mkdir. Building needs docker and a git ref,
# so the run is EXPECTED to fail later -- what matters is whether state/ exists by then.
set +e
PLANNING_STATE_DIR="$state" PLANNING_BACKUPS_DIR="$backups" PLANNING_ENV_FILE_PATH="$env_file" \
  PLANNING_FILES_DIR="$tmp/files" \
  timeout 120 bash "$SCRIPT" --dry-run HEAD >"$tmp/out" 2>&1
set -e

[ -d "$state" ]   || fail "publish.sh did not create $state (this is #1106; see $tmp/out)"
[ -d "$backups" ] || fail "publish.sh did not create $backups"
pass "a first run creates state/ and backups/ on a clean box"

# ── 2. The release path reads back what it wrote ───────────────────────────────────────────────
#
# Checked by reading the script, because running it would mean a real deploy. The claim is narrow:
# after writing $STATE/current it must read it back and refuse to report success if it is wrong.
grep -q 'recorded="\$(cat "\$STATE/current"' "$SCRIPT" \
  || fail "publish.sh no longer reads back \$STATE/current after writing it"
grep -q 'The new version IS live' "$SCRIPT" \
  || fail "the read-back failure must say the release is live, or somebody will assume it rolled back"
pass "the release path reads back the state it wrote, and says the release is live if it cannot"

# ── 3. The paths are still overridable ─────────────────────────────────────────────────────────
grep -q 'PLANNING_STATE_DIR' "$SCRIPT" || fail "PLANNING_STATE_DIR override is gone; this test would silently test nothing"
pass "the scratch overrides this test depends on are still there"

# ── 4. The image build still gets its token (#1046) ────────────────────────────────────────────
# Read from the script, because this test stops at the uploads check long before docker runs. The web
# build installs a private package; a `docker build` without the secret fails deep inside pnpm.
build_line="$(grep -n '^docker build' "$SCRIPT" || true)"
[ -n "$build_line" ] || fail "no 'docker build' line found in publish.sh; this check would test nothing"
echo "$build_line" | grep -q -- '--secret id=node_auth_token,env=NODE_AUTH_TOKEN' \
  || fail "publish.sh's docker build no longer passes the node_auth_token secret"
grep -q 'NODE_AUTH_TOKEN:-' "$SCRIPT" || fail "publish.sh no longer refuses early when NODE_AUTH_TOKEN is unset"
pass "the image build passes the package token as a secret and refuses without one"

echo "publish-state: 4 checks passed"
