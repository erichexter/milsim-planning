# M2 "Hardening": independent adversarial review (release gate, #1086)

Reviewed: `master` at `d377e9d`, plus the open PRs #1331 (#1084), #1336 (#1085) and #1340 (#1081) at their heads
`27a2bf9`, `ea78937` and `86e4000`. Merged before this review: #1334 (#1080), #1337 (#1082) and #1339 (#1083).
#1079 (the beta issue log) waits for the beta, so this review does not cover it.

I read BUILD-PLAN 6.2 and 6.6, ADVERSARIAL-REVIEW-2 Minors 17 and 23 to 26, the six M2 issues, every diff above and
the code around it. I looked at these shots next to their boards: X01-1440 (#1331), H01-1440 and H01-390 (#1340),
R01-1440, P05-320, P02A-360 and the landing picture `overview-1440.png` (#1336).

**Proven** means I measured it. **By reading** means I did not run it, and I give the lines. I ran no Playwright and
no test suite. This PR adds only this file.

**Who reviewed.** This is a new session in the lane E pane, with a cleared context. I did not write any M2 PR. But
branches with the lane E name built #1337 (R01) and #1340 (H01). If that is not independent enough for those two,
Wolf or Hex can give R01 and H01 to a second reviewer. I reviewed them in full anyway.

## Verdict

**FAIL. No blockers, four majors. Fix M1 to M4 (or Hex accepts them) before the M2 release.**

- The 360-px work (#1334) and the R01 sort (#1337) are sound. The sort runs on the server, is stable, and does not
  leak the email state to a player (`RosterListService.cs`, `case "email" when staffView`). It has a test with a control.
- The H01 picker (#1340) does what #1081 asks. It keeps every squad in "Move to" while one platoon shows.
- The one thing #1084 must prove is not true: the offline banner is **under** the X01 scrim, at about 3.5:1 (M1).
  The tests miss it, because none of them opens the dialog.
- MP2 "nothing lost" holds only for a clean offline event (M2).
- The C04 copy icon, named in #1084, is not changed (M3).
- The landing page will show the product saying "Send to Tracking opens in a later update", which is false (M4).

Counts: **0 Blockers, 4 Major, 5 Minor, 2 Nits.**

Tracking compat rules: no M2 PR touches `airsoft-app` or a Tracking route, request or field. The seven rules do not
apply to this milestone.

---

## 1. Blockers

None.

## 2. Major

### M1. The offline banner is under the X01 dialog scrim, at about 3.5:1 (X01; #1084, PR #1331)

- **Proven** from the PR's own shot `design/2026-12/m0-screens/X01-1440.png` (branch `lane-c/1084-touch-targets`).
  The banner text token is `--color-fg` `#E6E9EF`. In the shot it is `rgb(104,105,108)`. That is the token times
  0.45, which is the `backdrop:bg-black/55` scrim. The banner background `#2A2215` shows as `rgb(19,15,9)`, also
  times 0.45. Text on background measures **3.48:1**. #1084 asks for 4.5:1.
- **Why:** "Leave without saving?" is a native `<dialog>` opened with `showModal()`
  (`web/src/components/UnsavedChanges.tsx:21`). A modal dialog and its `::backdrop` are in the browser's top layer.
  No `z-index` can paint above the top layer. So `z-[60]` on the banner (`OfflineBanner.tsx:13`) only beats the
  `div` scrims.
- **Why the tests are green:**
  - `TouchTargets.test.ts` (PR #1331) finds scrims with the regex `fixed inset-… z-… bg-black`. The `<dialog>`
    backdrop does not match it. The test compares the banner only with the `div` scrims.
  - The e2e test "X01: the offline banner stays readable over a dialog scrim" never opens a dialog. It checks the
    banner on a page with no scrim.
- **Fix:** Show the offline line inside the dialog, or open `UnsavedChanges` as a non-modal `div` dialog with the
  same scrim pattern as `SendChangesDialog.tsx:87`. Then make the e2e test open "Leave without saving?" while
  offline. Assert that `document.elementFromPoint` at the banner centre is inside the banner, and run axe on it.
  Check that the new test is red on today's code.
- **Depends on:** the bug is on master. The tests that miss it are in #1331 (not merged).

### M2. MP2 "nothing lost" holds only when the browser reports offline first (MP2; #1083, PR #1339)

- **By reading.** The pause makes only the editor body inert (`MapEditorPage.tsx:70`). Three paths still lose a
  shape that is half drawn:
  1. **Leave the page.** "Done" (`MapEditorPage.tsx:53`) and the side menu are outside the inert block and still
     work offline. They unmount the editor, and the shape goes. The banner on the same screen says "a shape you
     were drawing stays on the map". There is no unsaved-changes guard on MP2.
  2. **A failed save.** The editor clears a route or zone before it saves it (`vendor/map-editor/Editor.tsx:652`,
     `:688`). A save in flight when the network drops, a captive portal (`navigator.onLine` is true), or a 5xx
     loses the shape. PR #1339 says so in its notes.
  3. **A reload** while offline. The draft is only in memory.
- **Why it matters:** #1083 says "nothing lost". Review 2 Minor 17 asked for drafts in local storage.
- **Fix:** At minimum, guard navigation with `useUnsavedChanges` while any draw mode has vertices. Better: keep the
  vertices of the open draw in `localStorage` and restore them on load. Test: offline, draw two points, click
  Done, expect the "Leave without saving?" dialog (control: online with no draft, Done navigates).
- **Also open on #1083:** no MP2 offline shot at 1440 and 390 is in the repo. The harness writes
  `MP2-offline-<w>.png`, but nobody ran it. #1083 stays open.

### M3. The C04 copy icon is not changed (C04; #1084, PR #1331)

- **By reading.** #1084 names the copy icon on C04 and E04. PR #1331 changes E04 (`RecruitingPage.tsx`) only.
  C04's icon is `ReadyPage.tsx:69-76`: `p-1.5` around a 16-px icon, so 28 px square on a phone. The rule in the PR
  is 44 px on a phone.
- The vitest guard lists RecruitingPage, GameDayPage and FactionSettingsPage only. The e2e test visits E04 and S03,
  not C04. Nothing would catch it.
- **Fix:** Give the C04 button the same classes as E04 (`h-11 w-11 … md:h-8 md:w-8`). Add `ReadyPage.tsx` to the
  `it.each` list in `TouchTargets.test.ts`.
- **Depends on:** #1331 (not merged).

### M4. "Send to Tracking opens in a later update" is false, and #1336 puts it on the landing page (E01, M01; #1085)

- **By reading.** `OverviewPage.tsx:196-197` ends both lines of the "Ready to send" card with "Send to Tracking
  opens in a later update". The Send page shipped in M1 (G01), and the side menu shows "Send to Tracking".
- PR #1336 uses a shot of this card as the landing page's product picture (`web/public/landing/overview-1440.png`).
  I opened it: the line is at the bottom of the card. PR #1336 notes it and leaves it.
- **Why it matters:** the landing page sells to a faction leader. Its one product picture says a core step is not
  built.
- **Fix:** Change the copy to point at Send (for example "Every item is ready. Send Raven to Tracking."). Then take
  `overview-1440.png` again with the harness. Add a vitest that the overview text has no "later update".
- **Depends on:** the copy is on master. It reaches the landing page only when #1336 merges.

## 3. Minor

- **m1. Two offline banners on MP2, and the map is cut off.** `AppShell.tsx:229` already shows the global banner.
  PR #1339 adds a second one (`map-paused`). The global one says "changes you have not saved are kept on this
  page", which M2 shows is not true on MP2. The editor height is `calc(100vh-56px)` (`MapEditorPage.tsx:36`), which
  does not count either banner, so the page scrolls. By reading.
- **m2. H01 with one platoon picked uses half the width** (PR #1340, H01-1440 shot). The grid stays
  `xl:grid-cols-2`, so the one card takes the left half. Names cut to "Al D…" and "Move to" wraps onto two lines.
  Fix: one column at full width when one platoon is picked.
- **m3. The plan tab strip clips at 320** ("Chang…" in P05-320). #1334 leaves it out on purpose, but #1080 says
  "No clipping at 360 and 320". There is no scroll cue. Fix it, or Hex accepts it.
- **m4. G08 is not on the landing page** (#1085). It is a Tracking screen and needs a shot from Tracking. #1085
  must stay open or be moved with that reason.
- **m5. The Announcements copy button is small** (`AnnouncementsPage.tsx:219`): a bare text button with no minimum
  size. It is not in #1084's list, but it breaks the same rule.

## 4. Nits

- **n1.** The landing picture shows "Dec 12–13, 2026" and "4 days to the event". After December it looks old.
  Shoot it from a seed date that moves, or crop out the countdown.
- **n2.** P05's nets list (#1334) puts the alternate channel next to the primary with no label. The old table had
  no header either, so a screen reader still cannot tell them apart.

## 5. Milestone issues

| Issue | State | PR | What is left |
|---|---|---|---|
| #1079 beta issue log | Open | — | Waits for the beta. Move it out of M2 or keep it as the first M2 item. |
| #1080 360-px variants | Closed | #1334 merged | m3 (tab strip at 320) |
| #1081 H01 picker | Open | #1340 open, MERGEABLE | m2 |
| #1082 R01 sort | Closed | #1337 merged | — |
| #1083 MP2 offline | Open | #1339 merged ("Part of") | M2, the MP2 offline shots |
| #1084 touch targets, banner | Open | #1331 open, **CONFLICTING** | M1, M3, m5 |
| #1085 M01 screenshots | Open | #1336 open, MERGEABLE ("Part of") | M4, m4 (G08) |

## 6. #1086 acceptance criteria

| Criterion | State |
|---|---|
| Reviewer is a different agent/session from the builders | A new session; see "Who reviewed" above for R01 and H01 |
| Blockers / Major / Minor / Nits with board IDs and file:line | This file |
| Every Blocker and Major fixed or accepted by Hex | **Not yet:** M1 to M4 are open |
| All milestone issues closed or moved with a reason | **Not yet:** see section 5 |
| Shots of every board at 1440 and 390 checked against the boards | Done for the shots listed at the top. MP2 offline shots do not exist (M2). C04, E04 and G05 shots in #1331 were not opened. |
| Tracking items follow the 7 compat rules | No Tracking change in M2 |
