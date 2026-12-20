#!/usr/bin/env bash
# The deleted-account feed needs its key (#1127).
#
#   check-account-feed.sh <env-file>     exit 0 when the key is set, 11 when it is missing or a placeholder
#
# Planning learns about accounts deleted in BLUFOR Tracking only through Tracking's deleted-account feed.
# The feed needs a shared key (Tracking__AccountFeedKey here, Planning__AccountFeedKey in Tracking's
# api.env, the SAME value). Without it the poller turns itself off, and a deleted person's Planning data
# stays. So publish.sh refuses to release without it, before anything changes. A placeholder from
# planning.env.example does not count. This script never prints the key.
# Kept apart from publish.sh so a test can run it without a build.
set -euo pipefail

ENV_FILE="${1:?usage: check-account-feed.sh <env-file>}"
k=Tracking__AccountFeedKey
v="$(grep -E "^$k=" "$ENV_FILE" | tail -n 1 | cut -d= -f2- || true)"
v="${v//[[:space:]]/}"
case "$v" in
  ""|*REPLACE*)
    echo "Refusing to release: $k is not set in $ENV_FILE (a placeholder does not count)." >&2
    echo "  Without it, an account deleted in BLUFOR Tracking keeps its Planning data. Set it to the same" >&2
    echo "  value as Planning__AccountFeedKey in Tracking's api.env." >&2
    exit 11 ;;
esac
