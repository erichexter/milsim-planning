#!/usr/bin/env bash
# The send needs its two store links (M1c review B1, #1267).
#
#   check-send-settings.sh <env-file>     exit 0 when fine, 10 when a link is missing or not usable
#
# The links are read at the LAST part of a send (SendJobExecutor, "emails"). Without them a whole game
# is already in Tracking when the send stops. So while sending is on, publish.sh refuses to release
# without both links, before anything changes. A placeholder from planning.env.example does not count.
# PLANNING_SEND_ENABLED=false skips the check, and compose.yml then turns sending off.
# Kept apart from publish.sh so a test can run it without a build.
set -euo pipefail

ENV_FILE="${1:?usage: check-send-settings.sh <env-file>}"
[ "${PLANNING_SEND_ENABLED:-true}" = false ] && exit 0

for k in Send__AppStoreUrl Send__PlayStoreUrl; do
  v="$(grep -E "^$k=" "$ENV_FILE" | tail -n 1 | cut -d= -f2- || true)"
  case "$v" in
    ""|*REPLACE*)
      echo "Refusing to release: $k is not set in $ENV_FILE (a placeholder does not count)." >&2
      echo "  Sending is on, and the last part of a send emails players this link. Set it, or release" >&2
      echo "  with PLANNING_SEND_ENABLED=false to turn sending off for this release." >&2
      exit 10 ;;
    https://*) ;;
    *) echo "Refusing to release: $k in $ENV_FILE is not an https address." >&2; exit 10 ;;
  esac
done
