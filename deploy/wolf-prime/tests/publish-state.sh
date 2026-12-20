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
  PLANNING_FILES_DIR="$tmp/files" PLANNING_KEYS_DIR="$tmp/keys" \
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

# ── 4. The send settings (#1267, M1c review B1) ────────────────────────────────────────────────
#
# Nobody could send in production: no key folder, no Send__Enabled, no store links. The links are Hex's to
# give, so the release must REFUSE without them and must not refuse with them. Both directions below.
CHECK="$HERE/../check-send-settings.sh"
run_check() { # $1 = env file, rest = extra environment; prints the exit code
  local f="$1"; shift
  set +e; env "$@" bash "$CHECK" "$f" >"$tmp/check.out" 2>&1; local c=$?; set -e; echo "$c"
}
good="$tmp/good.env"
printf 'Send__AppStoreUrl=https://apps.apple.com/app/id1\nSend__PlayStoreUrl=https://play.google.com/store/apps/details?id=x\n' > "$good"
[ "$(run_check "$good" A=1)" = 0 ] || fail "both links set was refused (the control failed): $(cat "$tmp/check.out")"

[ "$(run_check "$env_file" A=1)" = 10 ] || fail "an env file with no store links was not refused"
grep -q "Send__AppStoreUrl" "$tmp/check.out" || fail "the refusal does not name the missing setting"

printf 'Send__AppStoreUrl=https://apps.apple.com/app/id1\n' > "$tmp/one.env"
[ "$(run_check "$tmp/one.env" A=1)" = 10 ] || fail "one link of two was accepted"
grep -q "Send__PlayStoreUrl" "$tmp/check.out" || fail "the refusal does not name the Play Store link"

# The shipped example holds placeholders. Copying it unchanged must not pass.
cp "$HERE/../planning.env.example" "$tmp/example.env"
[ "$(run_check "$tmp/example.env" A=1)" = 10 ] || fail "the placeholder links from planning.env.example were accepted"
printf 'Send__AppStoreUrl=http://insecure.example/x\nSend__PlayStoreUrl=https://play.google.com/x\n' > "$tmp/http.env"
[ "$(run_check "$tmp/http.env" A=1)" = 10 ] || fail "an http store link was accepted"

# Sending off needs no links, and a rollback must never be blocked.
[ "$(run_check "$env_file" PLANNING_SEND_ENABLED=false)" = 0 ] || fail "PLANNING_SEND_ENABLED=false still demanded the links"
grep -q 'if \[ "\$rollback" = 0 \]' "$SCRIPT" || fail "publish.sh no longer skips the send check on --rollback"
grep -q 'check-send-settings.sh' "$SCRIPT" || fail "publish.sh does not run check-send-settings.sh; nothing enforces the links"
pass "a release is refused without both https store links, accepted with them, and a rollback is not blocked"

# ── 5. The compose file carries the keys and the send switch ──────────────────────────────────
COMPOSE_FILE="$HERE/../compose.yml"
grep -qE '^\s+DataProtection__KeysPath: /data/keys$' "$COMPOSE_FILE" || fail "compose.yml does not set DataProtection__KeysPath"
grep -qE '^\s+- \$\{PLANNING_KEYS_DIR:-[^}]+\}:/data/keys$' "$COMPOSE_FILE" \
  || fail "compose.yml does not bind a host folder to /data/keys (a ring inside the container is lost on each release)"
grep -qE '^\s+Send__Enabled: ' "$COMPOSE_FILE" || fail "compose.yml does not set Send__Enabled"
grep -q 'PLANNING_KEYS_DIR' "$HERE/../backup.sh" || fail "backup.sh does not copy the key folder"
pass "compose.yml binds the key folder, names it to the app and turns sending on; backup.sh copies it"

# ── 6. The deleted-account feed key (#1127) ───────────────────────────────────────────────────
#
# Without Tracking__AccountFeedKey the poller turns itself off, and an account deleted in Tracking keeps
# its Planning data with nothing showing it. The release must REFUSE without the key, accept it, never
# print it, and never block a rollback.
FEED="$HERE/../check-account-feed.sh"
run_feed() { local f="$1"; set +e; bash "$FEED" "$f" >"$tmp/feed.out" 2>&1; local c=$?; set -e; echo "$c"; }
printf 'Tracking__AccountFeedKey=feed-key-4b9e\n' > "$tmp/feed-good.env"
[ "$(run_feed "$tmp/feed-good.env")" = 0 ] || fail "a set feed key was refused (the control failed): $(cat "$tmp/feed.out")"
grep -q 'feed-key-4b9e' "$tmp/feed.out" && fail "check-account-feed.sh printed the key"
printf 'OTHER=1\n' > "$tmp/feed-none.env"
[ "$(run_feed "$tmp/feed-none.env")" = 11 ] || fail "an env file with no feed key was not refused"
grep -q "Tracking__AccountFeedKey" "$tmp/feed.out" || fail "the refusal does not name the missing setting"
printf 'Tracking__AccountFeedKey=   \n' > "$tmp/feed-blank.env"
[ "$(run_feed "$tmp/feed-blank.env")" = 11 ] || fail "a blank feed key was accepted"
[ "$(run_feed "$tmp/example.env")" = 11 ] || fail "the placeholder feed key from planning.env.example was accepted"
grep -q 'check-account-feed.sh' "$SCRIPT" || fail "publish.sh does not run check-account-feed.sh; nothing enforces the key"
awk '/check-account-feed.sh/ && prev ~ /rollback" = 0/ {ok=1} {prev=$0} END {exit !ok}' "$SCRIPT" \
  || fail "publish.sh does not skip the feed check on --rollback"
pass "a release is refused without the feed key (or with a placeholder), accepted with it, the key is never printed, and a rollback is not blocked"


# ── 7. The image build still gets its token (#1046) ────────────────────────────────────────────
# Read from the script, because this test stops at the uploads check long before docker runs. The web
# build installs a private package; a `docker build` without the secret fails deep inside pnpm.
build_line="$(grep -n '^docker build' "$SCRIPT" || true)"
[ -n "$build_line" ] || fail "no 'docker build' line found in publish.sh; this check would test nothing"
echo "$build_line" | grep -q -- '--secret id=node_auth_token,env=NODE_AUTH_TOKEN' \
  || fail "publish.sh's docker build no longer passes the node_auth_token secret"
grep -q 'NODE_AUTH_TOKEN:-' "$SCRIPT" || fail "publish.sh no longer refuses early when NODE_AUTH_TOKEN is unset"
pass "the image build passes the package token as a secret and refuses without one"


echo "publish-state: 7 checks passed"
