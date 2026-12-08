# M3 "Path B, small field": independent adversarial review (release gate, #1095)

Reviewed: `master` of milsim-planning at `d7a6023`, and `master` of airsoft-app at `origin/master` (`8baab3e`, which holds
PRs #60 and #61).

| In scope | Where | Merged |
|---|---|---|
| K00 field page (#1087) | milsim-planning #1333 | yes |
| K01 copy last year's event (#1088) | milsim-planning #1344 | yes |
| K02 event page (#1089) | milsim-planning #1349 | yes |
| K03 sign-up page (#1090) | milsim-planning #1355 | yes |
| T4 gate record, server (#1091) | airsoft-app #60 | yes |
| T6 Games list grouped by event (#1092) | airsoft-app #61 | yes |
| Path A check (#1093) | milsim-planning #1356 | yes, after I started (merge `69b30c5`); I read it at `247e41a` |
| K04 gate on the phone, offline (#1094) | mobile app work | **not reviewed** (out of scope for this review) |

I read BUILD-PLAN 6.7 and section 4 (T4, T6), README Q3, Q18, Q22 and M15/M16, API-COMPAT-PLAN, the issues #1087 to #1095,
every service, controller and entity of the field code, the sign-up page, the new Tracking files, and the
shots `K00`, `K01`, `K02`, `K03` at 1440 and `K02`, `K03` at 390 next to the boards. I did not open `K00-390` and
`K01-390`.

**Proven** means a test I wrote went red on today's code, with a control line that stayed green. **By reading** means I
did not run it, and I give the lines. The four proofs are in this PR, skipped so CI stays green:
`Fields/M3ReviewProofs.cs` (M1, M2) and `web/src/components/__tests__/M3PathAMenu.test.tsx` (M3). The fixer removes
`Skip` and makes each test pass. I ran no Playwright and no full suite.

**Who reviewed.** A new session in the lane C pane, with a cleared context. I wrote none of the PRs above.

## Verdict

**FAIL. No blockers, four majors. Fix M1 to M4 (or Hex accepts them) before the M3 release.**

- The field model is sound. Access is one rule, with one 404 for "no such field" and "not yours". The owner is unique
  by index. Transfer and account delete move both rows in one save. A test scans the model for a waiver column.
- K01 sends nothing on create and copies sections with their audience, so leaders-only text stays leaders-only.
- The public K03 page shows counts, the rules and the organizer's name only. No roster name, no briefing, no address.
- The balancing code is a pure function with unit tests, and it keeps friends together in the normal case.
- But the one thing G10 exists for does not work end to end (M1). A required form field promises something no
  screen delivers (M2). Path B does change a path A screen, and the check built to catch that cannot see it (M3).
  The Planning half of T4 and the phone half of T6 are not built (M4).

Counts: **0 Blockers, 4 Major, 9 Minor, 3 Nits.**

## Acceptance of #1095

| Criterion | Result |
|---|---|
| Reviewer is not a builder | Met. |
| Review file lists B / M / m / n with board ids and evidence | Met, this file. |
| Every Blocker and Major fixed or accepted by Hex | **Open.** M1 to M4. |
| All milestone issues closed or moved with a reason | **Open.** #1087 to #1090 have merged code and stay open only because their PRs said "Part of". Close them once their screenshots are accepted. #1091, #1092, #1093 and #1094 must stay open (M3, M4). |
| Screenshots of every board at 1440 and 390 checked | Partly. See "Shots" below. |
| Tracking changes follow the 7 compat rules | Met for rules 1 to 6. Rule 7 not checked. See "Tracking compat rules". |

---

## 1. Blockers

None.

## 2. Major

### M1. G10 never groups the two side games: both games get a different `planningEventId` (G10, K02; #1092, airsoft-app #61)

- **Proven.** `M3ReviewProofs.M1_both_side_games_of_one_field_event_carry_the_same_planningEventId` sends both sides
  of one field event to the fake Tracking. It reads the link of each game. The control (both games carry an id) passes.
  The check "one shared id" fails: it finds two different ids.
- **Why:** `SendJobExecutor.PlanningLinkAsync` (`Send/SendJobExecutor.cs:~516`) builds the link with `r.Plan.Id`, the
  side's own plan id. The two sides of one event are two plans, so they have two ids. Tracking's list groups by
  `planningEventId` (`gameGroups.ts`). Every group has one game.
- **Why the tests are green:** the T6 tests in airsoft-app (`gameGroups.test.tsx`) hand-write one shared id. The K02
  "Send both" test in Planning does not read the link at all.
- **Fix:** For a plan with `FieldEventId`, send `FieldEventId` as the event id. Keep `Plan.Id` for path A. Think about
  `planningUrl` too: it should open K02's event page, or each side's own plan, but not a page the player cannot use.
  Then un-skip the proof.
- **Why it matters:** #1092 says "Organizer switches between BLUFOR and OPFOR games". The grouped list is the feature.

### M2. K03 requires an emergency contact and says "Only the organizer sees this." No screen shows it (K03; #1090, PR #1355)

- **Proven.** `M3ReviewProofs.M2_the_organizer_can_read_the_emergency_contact_a_player_gave` signs a player up with an
  emergency contact. The organizer then reads the roster list, the roster CSV and the K02 event page. The control (the
  roster read returns the player) passes. None of the three holds the contact.
- **By reading:** `grep EmergencyContact` finds only the entity, the column setting and `SignUpService`. Nothing reads
  it. The field asks for it as a required answer (`SignUpService.cs:~95`), and the K03 board and shot say
  "Only the organizer sees this."
- **Why it matters:** The field collects a third person's phone number and stores it, and the person who needs it at
  the gate cannot get it. A player gives it because the page says the organizer will have it. Also check what happens on
  delete: `AccountDeletionService` frees the roster row but keeps this text.
- **Fix:** Show it to the organizer on the roster (staff view only, with a test that a plain player and a squad leader
  get nothing, and a control), and add it to the staff CSV. Or remove the question and the promise. Decide with the
  field's gate process. Then un-skip the proof.

### M3. Path B changes a path A screen, and the check for it cannot see it (BUILD-PLAN 6.7; #1087, #1093, PR #1333, PR #1356)

- **Proven.** `M3PathAMenu.test.tsx` renders the signed-in header for a person with no field. It opens "Account
  menu". The control (the "Account settings" item is there) passes. "Your fields" is also there, and the test fails.
- **Why:** PR #1333 adds `<Link to="/fields">Your fields</Link>` to `UserMenu` (`AppShell.tsx:137`), with no condition.
  Every signed-in person sees it, a path A faction leader and a plain player included. BUILD-PLAN 6.7 and #1093 say
  path B "changes no path A screen", and "Zero diffs on path A boards".
- **Why the check says zero:** PR #1356 compares screenshots. No shot opens the account menu, so a changed menu is not
  in any picture. The same check also measures its own noise at 46 of 136 files different on two runs of one tree. A
  tool that differs on a third of the files by itself cannot back the sentence "Path B changes no path A screen"
  without a human reading each of the 32 diffs. The author did read them and lists causes, but the menu is not in
  the set.
- **Fix:** Show the menu item only to a person who runs a field (a cheap `GET /fields` that is not empty), and show a
  way to start a first field on the path B start page, not in the menu of every account. Add a case to the #1356
  tool or to `shots.mjs` that opens the account menu on one path A board. Hex decides where the first entry to a
  field lives.
- **Depends on:** the bug is on master. #1356 is merged. Keep #1093 open: its sentence "Path B changes no path A screen" is not shown.

### M4. The Planning half of T4 and the phone half of T6 are not built (#1091, #1092, #1094)

- **By reading, and a search.** `grep -ri gateScan` in `web/src` and `MilsimPlanning.Api` finds no hit. #1091 needs
  "Planning G05 reads `gateScannedAt` for path B" and "Planning reads the /meta feature and hides or greys out the
  feature when the server lacks it". Neither exists. PR #60 says so itself ("Planning-side criteria are Planning
  work").
- **T6 is the web Games list only.** BUILD-PLAN section 4 (T6) and the G10 board are the **phone** switcher
  (`GameSwitcherViews.swift`, Android). PR #61 changes `apps/web` only. #1092 says "Organizer switches between BLUFOR
  and OPFOR games". That does not hold on a phone, and not on the web until M1 is fixed.
- **Why it matters:** The M3 promise is a gate with no signal, in the staffer's hand. Today Tracking has the server
  routes and a web roster button. There is no phone screen, and Planning does not show who came.
- **Fix:** Keep #1091, #1092 and #1094 open with these lines as the list of what is left. Hex decides if G05 and the
  phone work belong to M3 or move to a later milestone, with that reason on each issue.
- **Not reviewed:** K04 (#1094). I could not run it, and it is not built in the repos I read.

---

## 3. Minor

- **m1. Auto-balance re-deals every player with no warning.** `FieldEventPage.tsx:59` posts straight away. In
  `SideBalancer.Balance` the player's current side and squad count only for the "moved" sentence. A squad the organizer
  built by hand is lost with one click, and there is no undo. Fix: confirm first ("This moves up to N players"), or keep
  players where they are when the sides are already within one group of equal.
- **m2. One player can pull a crowd to one side.** `SideBalancer.Groups` joins every name in "Play with" (200 characters,
  about 25 short callsigns) and every shared "Team" text. A group goes whole to one side. In a 40-player field, one
  sign-up that names 30 players makes a 30 / 10 split. The page shows the counts, so the organizer can see it, but the
  button then cannot fix it. Fix: cap a group at the squad size for the side choice, or ask for a mutual name.
  By reading `SideBalancer.cs:~120`.
- **m3. The K02 shots are stale.** Both K02 shots predate #1355. They show no "Publish sign-up" button, no "Sign-up
  open" chip and no "Copy sign-up link", and `FieldEventPage.tsx:93-123` has all three. The board also has "Sign-up" and
  "Gate (in the Tracking app)" items in the side menu and "58 imported from your ticket export" under the title. The
  page has the first two nowhere. Retake the shots in both states.
- **m4. K01 has no step to upload the field's ticket export.** #1088 lists it, and the board has "Selling tickets on your
  own site? Upload its export (Excel or CSV)". The page has no such text. A field can only import on one side's own People
  page, and then press Auto-balance.
- **m5. "Publish sign-up" can email last year's players twice.** `SignUpService.PublishAsync` reads `SignUpPublishedAt`,
  then writes it. Two requests at once both read null. A double click on the button is enough. Fix: update with a
  condition (`WHERE SignUpPublishedAt IS NULL`) and send only when one row changed. By reading `SignUpService.cs:~150`.
- **m6. The cap check and the insert are two steps.** `PlaceAsync` counts places, then the caller adds the row. Two
  sign-ups for the last place can both pass. By reading `FieldEventPageService.cs:~215`. The overshoot is small, and
  the gate decides on the day. Say so in the page copy, or lock per event.
- **m7. Gate scan (airsoft-app #60): two taps can leave a mark after Undo, and the time is the server's.**
  `GateScans` has a non-unique index on `(EventId, MemberId)`. Two marshals who tap at once add two rows, and one Undo
  removes only the newest. The route also has no `scannedAt` field, so a mark made offline and synced later (K04) reads
  as the sync time. Fix the first with a unique index and an upsert. Decide the second before K04: accept an optional
  `scannedAt` (additive, clamped to a sane range).
- **m8. After a handover, the new owner sees no "last year" to copy.** `FieldEventService.SourcesAsync` lists only events
  whose sides the caller leads. Transfer (K00) changes the field's roles, not the plans'. The new owner has no role on last
  year's plans until the old owner adds them to both sides. K00 and K01 are written as one story. At least say it
  on K00's transfer dialog.
- **m9. Any account can ask whether an email has an account.** `FieldService.AddStaffAsync` answers 404 `noAccount` or 409
  `alreadyStaff`. Anyone can make a field (up to 20) and so become an owner, with no check. Fix: invite by email as for
  plan staff, and give one answer for both cases.

## 4. Nits

- n1. K01's button reads "Create Cedar Hill Winter Op 2027". The board says "Create Winter Op 2027". The date and the hours
  are native pickers, not the board's text fields.
- n2. The K00 shot lists all three events as "draft" with no player counts. The board has "sign-up open · 96 of 120" and
  "ended". It is the seed, not the code, but the shot does not show the line it claims to.
- n3. `gateScannedAt` is readable by every player on the roster, as `checkedIn` is. It says who came through the gate.
  This is consistent with today's roster, so no change is needed. Note it for the privacy copy.

---

## Shots

Checked next to the board: K00, K01, K02, K03 at 1440. Checked at 390 (there is no 390 board): K02, K03. Not opened:
K00-390, K01-390.

- K00, K01 and K03 follow their boards (layout, copy, controls). The differences are in the nits above.
- K03 at 390 puts the form before the places list, which is right for a phone.
- K02 does not match its board (m3).

## Tracking compat rules (API-COMPAT-PLAN)

- **#60 (T4).** Rule 1: two new routes, one new response field, last in the object. Rule 2: no old route changes meaning.
  Rule 3: the request body is optional and defaults to `manual`. Rule 4: refusals keep a readable `error` and add
  `reason`. Rule 5: `OldClientContractTests` records a marked player on the old roster. Rule 6: `/meta` lists
  `members.gateScan`, and Planning does not read it yet (M4). Rule 7: **not checked**: whether the server is deployed
  is for Hex.
- **#61 (T6).** `GET /events` gains `planningEventId`, `planningUrl`, `planningSide`, `planningEventName`. They are
  additive and nullable, and a test shows null for a game made in Tracking. Rule 7: not checked.
- I found no rule broken. M1 is a Planning bug, not a Tracking one.

## Not covered

K04 and the offline gate on a phone. The check "a player with no app plays" (a field test). The timed run "year two takes
minutes". I ran none of these, and no test in the repo times them.
