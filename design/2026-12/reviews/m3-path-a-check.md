# M3 path B acceptance: path A screens (#1093)

BUILD-PLAN §6.7 says path B "changes no path A screen". This check tests that claim with screenshots.

## Result

Path B changes no path A screen. All 136 path A shots match, except for run noise. No difference comes from path B.

## Method

1. Build two trees from the same commit:
   - **After:** `master` at `67c1f1c` with `lane-r/1090-sign-up` (`2502bc8`) merged. That branch holds K02 (#1349) and K03 (#1355). The merge is `5e0b6ac`.
   - **Without path B:** the after tree with K03+K02, K01 (#1344) and K00 (#1333) reverted. The result is `28ba5a7`.
2. Start a local stack for each tree (`docker compose`, fresh database, dev seed).
3. Run `pnpm shots` (all boards) against each stack.
4. Compare the shots with `tools/shots-diff.py`. It compares the size and every pixel of each file.
5. Shoot the tree without path B a second time. This gives the noise of two runs of the same code.

Both trees ran the same harness for the path A boards. The revert removes only the K board tests.

## Numbers

| Comparison | Compared | Identical | Different |
|---|---|---|---|
| Without path B, run 1 against run 2 (noise) | 136 | 90 | 46 |
| Without path B against after | 136 | 104 | 32 |

I looked at the changed area of each of the 32 files. Each change is one of these:

| Cause | Boards |
|---|---|
| Random test email (`lead1440.NNNNN@example.com`) | A02, A05 |
| Random join-link tail and the stack port | C04, E04, B04 (briefing URL), S05 (MCP URL) |
| Random token | S05 |
| Wall clock or relative time ("1 min ago", "22:01 UTC", game clock) | CM2, E01, E02, G01, G03, G06, P05, P06 |
| List order of unconfirmed emails changes between runs | G01 (390) |
| Random avatar initials | O02 (390) |
| Loading skeleton caught at a different moment | O04 |
| Antialiasing at a box corner, one step in one channel, at most 25 px | C01, C02, C05 |

None of these is a layout, copy or color change. The noise run shows the same causes on other boards (A01, O01, S01, X01 and more).

## Against the review shots

The baseline is `m1a-screens`, `m1b-screens` and `m1c-screens`. Against the after shots, 55 of 112 match and 57 differ. The tree without path B gives the same set, less three noise files (C01 and C05 at 1440, O02 at 390). So the path A PRs merged after each review cause them, not path B. Examples: the landing page screenshot (#1336) and touch targets (#1331). The roster sort (#1337) and the platoon picker (#1340) are two more.

## The tool and its test

`tools/shots-diff.py BASELINE... --after DIR [--out DIR]` exits 0 only when every file matches. With `--out` it writes each changed shot with the changed pixels in magenta.

`tools/tests/shots-diff-test.py` checks four cases: an identical copy passes, a one-pixel change fails, a missing shot fails, and an empty baseline is an error.

The test found two real bugs in the first version. Both made a changed shot read as identical:

- On RGBA, `getbbox()` looks only at the alpha band. The difference of two opaque shots has alpha 0, so every shot matched. The first run said "136 identical" for that reason.
- `convert('L')` rounds a one-step change in one channel to 0.

Both are fixed. The test passes now, and it failed before each fix.

## What this PR does not do

- **Check-in and a walk-up add in airplane mode, synced later.** This is K04 and T4 in Tracking (`airsoft-app`). It needs a real phone. Not done here.
- **A player with no app plays.** Planning gives this player the sign-up page (K03) and the print briefing (B04). Neither needs the app. Playing a game without the app is a field test, so a machine cannot check it.
- **Screenshots of every touched screen.** This PR changes no screen. The K00 to K03 PRs have their own shots in `m3-screens`.
- The result for K02 and K03 depends on #1349 and #1355 as they are now. If they change before they merge, run the check again.

## Run it again

```sh
docker compose up -d --build --wait planning-pg fake-tracking && docker compose up -d --build edge planning
export PLANNING_URL=http://127.0.0.1:$(docker compose port edge 80 | sed "s/.*://")
SHOTS_DIR=/tmp/after node tools/shots.mjs
python3 -I tools/shots-diff.py /tmp/before --after /tmp/after --out /tmp/diff
```
