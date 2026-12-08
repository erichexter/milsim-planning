#!/usr/bin/env bash
# Checks out erichexter/airsoft-app at the commit pinned in TrackingPin.cs, into milsim-platform/tracking-src.
# Shallow, one commit. Safe to run again: a checkout already at the pin is left alone.
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
pin="$(grep -oE 'Sha = "[0-9a-f]{40}"' "$here/src/MilsimPlanning.TrackingContract.Tests/TrackingPin.cs" | grep -oE '[0-9a-f]{40}')"
[ -n "$pin" ] || { echo "no pin found in TrackingPin.cs" >&2; exit 1; }
dest="${TRACKING_SRC:-$here/tracking-src}"
if [ -d "$dest/.git" ] && [ "$(git -C "$dest" rev-parse HEAD)" = "$pin" ]; then echo "tracking-src already at $pin"; exit 0; fi
rm -rf "$dest"; mkdir -p "$dest"
git -C "$dest" init -q
git -C "$dest" remote add origin "${TRACKING_REPO:-https://github.com/erichexter/airsoft-app.git}"
git -C "$dest" fetch -q --depth 1 origin "$pin"
git -C "$dest" checkout -q FETCH_HEAD
[ "$(git -C "$dest" rev-parse HEAD)" = "$pin" ] || { echo "checkout is not $pin" >&2; exit 1; }
echo "tracking-src at $pin"
