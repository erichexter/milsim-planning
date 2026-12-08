# M1d "After the send": independent adversarial review (release gate, #1075)

Reviewed: `master` at `2be4a14`. Milestone issues #1064 to #1074 and #1207, and the merged PRs #1201 to #1220 that touched them. In
`erichexter/airsoft-app`: PR #46 (T5 unit rename) and PR #47 (T11 role route). I looked at PRs #48 and #49 (T8, T10) by their diff
only. I read the M1d boards (G05, G06, S04), the builders' screenshots (`m1-screens`: G06 at 1440 and 390, S04 at 1440;
`m0-screens`: G05 at 1440), BUILD-PLAN 3.2, 3.3, 4 and 6.2 to 6.4, README section 2 and 3, API-COMPAT-PLAN, and REVIEW-M1A, M1B and
M1C. I did not build any of this milestone.

Method: I read the code behind the change list, the update job, withdraw, game day, the three MCP tools and the two Tracking PRs.
Then I wrote throw-away tests against the real app with a real Postgres (`nice -n 10`, one test process at a time). I did one more
throw-away test against the real Tracking code in `airsoft-app`. The tests are not in this PR. **Proven** means the test failed the
way the finding says. **By reading** means I did not run it, and I give the lines. I ran no Vitest, no `tsc -b` and no Playwright. I did
not open the S04 and G05 shots at 390.

## Verdict

**FAIL. Two blockers and thirteen majors. Do not release M1d as built.**

- The pieces around the update are careful. The lock is the database. A revoked player is never sent in a row. The owner's row is never
  written. A removal only revokes a person that Planning sent. The MCP tools use the confirm step and the caller's own token
  (section 6).
- But the headline promise of G06 does not hold against the real Tracking. A field move that a marshal makes in Tracking is
  **invisible** to Planning, so the conflict row never shows and the move is overwritten (B1). The test double moves players in a way
  the real server does not. A unit rename does not reach the players' roster, and the next roster write brings the old unit back (B2).
- A withdrawn side can still be updated and still gets its map reminder (M1, M2). Withdraw can leave a "Raven is withdrawn" order in a
  live game (M3). A stopped first send can be neither withdrawn nor deleted (M4).
- Several screens say something that is not true (M6, M8, M10, M11, M12).

Counts: **2 Blockers, 13 Major, 9 Minor, 4 Nits.**

Tracking compat rules (the seven rules): PRs #46 and #47 follow most of them. Both are additive, list a `/meta` feature, and extend
the contract tests. The gaps are one changed route (m4) and one missing contract test: no test checks the roster `unit` field after a
rename or a field move (B1, B2).

---

## 1. Blockers

### B1. Planning reads the wrong field, so a field move is invisible and Planning overwrites it (G06 amber row; #1065; README Q5; BUILD-PLAN 3.1 M8)

- **Proven (A1, R1, R2).** Against the real Tracking code, a marshal moves a player with `PUT /events/{id}/members/{w}/unit`. The
  roster then shows the old `unit` text and the new `unitWireId`. A1 output: `START unit=Alpha/A-1 unitWireId=2`, then
  `AFTER FIELD MOVE unit=Alpha/A-1 unitWireId=3`. In Planning's tests with a double that does what the real route does:
  - R1: the conflict review shows 0 conflicts (expected 1). An update with no choice made then writes the Planning unit over the field
    move (`unit=2nd Platoon`).
  - R2: a role change on a Tracking without `members.role` re-imports the stale label and puts the player back in the old squad.
    A callsign change does the same, and a callsign change has no route at all.
- **Problem:** `PUT …/members/{w}/unit` sets only `UnitId` (`airsoft-app CommandEndpoints.cs:128-140`). The `Unit` text is "display and
  import metadata only" (`Domain.cs:182-189`) and is changed only by a roster import (`Program.cs:562-563`). `GET roster` returns
  both fields (`Program.cs:972,979`). Planning compares the text: `SendUpdatePlan.cs:98` (conflict test), `:163` (unit for a role or
  callsign row), `:192` (the row it writes). It never reads `UnitWireId` (`TrackingApiModels.cs:80`).
- **Why the tests are green:** `FakeTrackingGame.MoveMember` (`FakeTrackingGame.cs:141-151`) changes the text and the unit id
  together. The real route does not. `SendUpdateTests.cs` (`A_role_change_after_a_field_move_keeps_the_move`, the conflict tests)
  therefore test a Tracking that does not exist.
- **Why it matters:** "A field move wins until a leader chooses" is Q5. It is the reason G06 reads the roster first. As built, the one
  live move route in the apps is the one Planning cannot see. The role route (T11) saves role changes only. Moves and callsigns stay
  exposed.
- **Fix:** Build the "unit now" of each member from `UnitWireId` and `GET units` (parent name and own name make the same label
  Planning uses). Use that in `FindConflicts`, in the unit of a row, and in the read-back. Change `MoveMember` in the fake to the real
  behavior and keep the old test as the control. A server fix also helps the apps: make `unit` in `Shapes.Member` come from `UnitRef`
  when there is one (same field, same shape). Add that as a contract test.

### B2. A unit rename does not reach the roster, and the next roster write brings the old unit back (G06 "Unit renamed"; #1066; #1071; T5)

- **Proven (A1, R6, R7).**
  - A1: after `PUT …/units/{w}` renames a squad, the roster still says `unit=Alpha/A-1` for a member who is in it.
  - R6: rename "1-2 Cobra" to "1-2 Cobra II" and send it. Then change one player's callsign in that squad and send. Tracking now has
    both "1-2 Cobra II" and a new "1-2 Cobra", and the player sits in the new old-named squad. The rename is undone for that player.
  - R7: rename a squad and move a player into it in one update. The roster part runs first (`SendUpdatePlan.PartOrder`) and makes a
    new squad named "1-2 Cobra II". The rename part then stops: "1-2 Cobra II already exists next to 1-2 Cobra in Tracking. Rename
    one of them in Planning." The job stays `stopped`. It holds the send lock. A retry stops at the same place (see M9).
- **Problem:** T5 changes only `unit.Name` (`airsoft-app CommandEndpoints.cs:69-84`, PR #46). It does not touch the member `Unit` text. Planning's
  rows carry that text (`SendUpdatePlan.cs:163,192`), and a roster import builds units from it (`Program.cs:501-508`). The apps read the
  text: iOS groups the roster by `unit` (`RosterView.swift:261`), and Android parses `unit` (`RosterParser.kt:91`). PR #46 says "none
  needed in the apps (they reread units)". They do not read units for this. Planning's G03 and G05 show the same stale text
  (`GameDayService.cs:93`, `GameDayRow.Unit`).
- **Why the tests are green:** `FakeTrackingGame.RenameUnit` says "members keep the label they were imported with" and then no test
  follows the effect. The fake also refuses a duplicate sibling name with 409 `unitNameTaken`; the real route does not (m4). So R7 is a
  stop in the fake and a silent duplicate in production.
- **Fix:** Same server fix as B1 (derive `unit` from the unit record), or make T5 rewrite the text of the members in that unit. Run the
  rename part before the roster part, and send moves by unit id, not by label. Add a contract test: rename, then `GET roster`.

---

## 2. Major

### M1. A withdrawn side can still be updated (S04; #1068; #1065)

- **Proven (R3).** After a withdraw, `GET /send/changes` lists changes and `POST /send/update` answers 202 and queues a job against the
  ended game.
- **Problem:** `SendUpdateService.StartAsync` (`SendUpdateService.cs:70-82`) and `SendChangesService.ChangesAsync` never read the plan
  status. M1C M2 added `planEnded` to the first send (`SendJobService.cs:77-80`) but not to the update. The MCP tool has the same hole.
- **Fix:** Refuse with 409 `planEnded` in both, and hide "Send changes" on G03 for an ended side.

### M2. A withdrawn side still gets its map reminder (S04; G02 "remind players")

- **Proven (R11).** The send is marked "remind players". The side is withdrawn. At 20:00 the evening before, the log says
  "map reminder sent to 1 players".
- **Problem:** `SendScheduler.RemindAsync` (`SendScheduler.cs:115-117`) selects Done jobs with `RemindPlayers` and never reads the plan
  status. The player just got an email that the game ended, and then gets "download the event map".
- **Fix:** Skip an `Ended` plan, and clear the flag when the side is withdrawn.

### M3. Withdraw posts its order before it ends the game, so a failed end leaves the order in a live game (S04)

- **Proven (R4).** Tracking answers 500 on `POST /end`. The screen shows "BLUFOR could not be reached". The plan stays `InTracking`.
  The game state is still `Scheduled`, and `orders` went from 1 to 2: "Raven is withdrawn" is in a live game.
- **Problem:** `WithdrawService.cs:95` calls `PostOrderAsync` first. Line 100 ends the game. The class text and the 403 message
  say "Nothing was changed". The order is a change. Players who open the app see "Raven is withdrawn" for a game that goes on.
- **Fix:** End the game first, then post the order (the order is best effort already). If the end fails, post nothing.

### M4. A stopped first send can be neither withdrawn nor deleted, and each message sends the leader to the other (S04; #1068)

- **Proven (R9).** A send made the game and stopped on a later part. The Danger zone says: not in Tracking, "delete the plan instead
  if it is empty" (`WithdrawService.cs:78`). Delete says: "This side was sent to Tracking. Withdraw it instead." (`:164-168`). Both
  return 409.
- **Why it matters:** The game exists in Tracking with units and players. The plan has no way to end it from Planning. The lock also
  holds (M9).
- **Fix:** Let withdraw end a game that a send made, whatever the plan status, when a job has a `TrackingEventId`. Say so in the
  delete message.

### M5. A new point also re-sends a greyed changed point as a second point, and the baseline then forgets both (G06 points; #1066)

- **Proven (R5).** "Rally point" is moved in Planning (the row is greyed: "Tracking cannot edit or remove this yet"). A new "Water point"
  is added and ticked. After the update Tracking holds two "Rally point" copies, and the list is empty.
- **Problem:** The points part sends the whole area, not the ticked rows (`SendJobExecutor.cs:172,581`). A moved point does not match
  `SamePoi`, so it is created again. `Settle` then takes the whole area (`SendUpdatePlan.cs`, `AreaPoints`). A removed point
  disappears from the list too, but stays in Tracking. The greyed rows are the promise "stays in Planning".
- **Fix:** In an update, send only points and zones that are new by id. Settle only those. Keep the greyed rows in the baseline.

### M6. "He can be added back by a leader" is false, and the row never clears (G06 removal; #1065)

- **Proven (R13).** Remove a player (status Waitlisted) and send. Put them back and send. They stay revoked. The job is `done`, its
  detail says "0 players changed · … KITE was removed in Tracking. They are not added back.", and the `add` row is still on the list.
- **Problem:** The removal row text is `SendDiff.cs:91`. The code refuses to send a revoked member (`SendUpdatePlan.cs:159`), as it
  must. Tracking has `POST …/members/{w}/unrevoke` (`EventAccess.cs`, NeedsAdmin). Planning does not call it.
- **Fix:** Call `unrevoke` for an `add` of a person Planning revoked (then import their row), or change the text and take the row off
  the list with a reason.

### M7. Co-leader changes never reach Tracking (G06; S03; #1065)

- **Proven (R10, R14).**
  - R10: remove a co-leader from the staff. G06 shows no change. In Tracking the person is still `FactionLeader`. They can still move
    players and end the game. `StaffService.cs:247` queues the token revoke and does nothing in Tracking.
  - R14: add a co-leader after the send. G06 shows no change. Tracking does not have them. Only the first send adds co-leaders
    (`SendJobExecutor.cs:CoLeadersAsync`).
- **By reading, follow-on:** That new co-leader can open G06 and press send. Their token has no member row. The roster read hides
  addresses from them (`Program.cs:957-964`) and `POST /roster` needs admin (`EventAccess.cs`). Tracking answers 403.
  `SendJobExecutor.cs:108` treats any 401 or 403 as "the token was lost" and queues its revoke. The screen then says "no longer accepts
  the sender's access".
- **Fix:** Add a "co-leader added" and a "co-leader removed" row to G06. A removal revokes or lowers the Tracking member. Refuse an
  update from a co-leader who is not in the game, with a clear sentence, and do not mark the token lost on a 403 for rank.

### M8. A stopped update shows the words of a first send (G04 on an update; "what the leader sees when Tracking is down")

- **By reading.** `SendJobView` has no kind (`SendJobService.cs:32`). The progress page (`SendPage.tsx:444-450,486`) says "N parts did
  not arrive. Players have not been told yet.", "The invites and the first order go out when every part is in" and "Players have not
  seen anything yet, so they do not need to download again."
- **Problem:** For an update that is false. The roster part may already have moved players in Tracking. No invite or order is
  waiting. PR #1284 fixes the first-send sentence only. An update job has `emailed = 0`, so it still says "not been told yet".
- **Also:** A done update says "Raven is in BLUFOR Tracking. Every part arrived." even when it did nothing (M6, m2).
- **Fix:** Add `kind` to `SendJobView`. Write update words: "2 of 3 parts are in. The rest is not sent. Retry, or leave it."

### M9. A stopped update has no way out, and it holds the lock (G06 lock; #1064)

- **By reading, with R7 as the proof that it can happen.** Only the sender can retry (`SendJobService.cs:329`). Only a scheduled send or
  a stranded one (sender left the staff) can be cancelled (`:225-245`). So a stopped update whose sender stays on staff has one exit:
  the retry. If the retry fails the same way (R7), nobody can send an update or withdraw-and-update, and nothing says so. Withdraw does
  work while a job is stopped (it checks only Queued and Running, `WithdrawService.cs:80`), but see M1.
- **Fix:** Let the owner or the sender drop a stopped update job. Nothing is lost: the baseline moved only for the parts that
  finished. Say "drop this update" next to "Retry".

### M10. The conflict review answers 503 when Tracking is down, and the dialog shows nothing (G06; #1065)

- **Proven (R12).** With `GET roster` failing, `GET /send/changes/review` answers 503 `trackingUnavailable`.
- **Problem:** `ReviewAsync` catches only `TrackingApiException` (`SendUpdateService.cs:64`). A 5xx, a timeout and a dropped
  connection are `TrackingUnavailableException`. The sentence "Tracking did not answer, so field moves cannot be checked now" (line 66)
  only appears for a refusal. The dialog (`SendChangesDialog.tsx:58-62,125-126`) does not read `review.isError`. So in the one case
  the sentence was written for, the leader sees every move ticked and no note. `GameDayService` and `TrackingStatusService` already
  catch both types.
- **Fix:** Catch both. Add a test that fails the roster read with a 500.

### M11. G06 promises two things that no code does (G06 copy; board G06)

- **By reading.** "Players who move get a message" (`SendDiff.cs:74`) and "We offer an announcement draft" (`:105`). The board has
  both. Nothing in the update job emails a moved player, and no code offers a draft after a moved start (`grep` for
  "announcement" in `Send/` and in `SendPage.tsx`, `TrackingPage.tsx`, `SendChangesDialog.tsx` finds only the two strings). The G06
  screenshots show both sentences as fact.
- **Fix:** Build the draft (the announcement service exists), or change the board and the copy. Do not ship the two sentences.

### M12. G05 and G03 read the wrong job after an update (G05; G03; #1069, #1056)

- **Proven (R8).** On game day the walk-up count is 5. After one update it is 0.
- **Problem:** `GameDayService.cs:49` takes the last Done job of any kind. An update job has no `JoinCodeId` (`:82,97`), and its
  sender can be another leader. G03 filters on `Kind == Send` (`TrackingStatusService.cs:67`), so the two pages differ.
- **Same family, by reading:** G03's amber "N roster · N map changes" card counts activity since the first send finished
  (`TrackingStatusService.cs:134`). An update sends those changes and the card stays. It says "changes not in Tracking" for things that are.
- **Fix:** Use the last `Send` job for the code and the game, and take "pending" from the G06 diff.

### M13. The saved baseline of the first send is the plan at the end, not what the send put in Tracking (#1064)

- **By reading.** `SendChangesService.CaptureAsync` runs after the last part (`SendJobExecutor.cs:128`). Each part reads Planning at its
  own time, and nothing locks the plan during a send ("You can leave this page. The send keeps going"). A stopped send can wait for
  hours before the retry. A move, a point or a unit edit made after its part ran is saved as "sent" and G06 never lists it.
- **Fix:** Build the baseline from what each part wrote (the part knows its rows), or save the plan's state at the start of each part.

---

## 3. Minor

- **m1. File changes in the briefing are not a change.** `SentSection` has no files (`SentState.cs`). After PR #1260 an update sends
  files again (it replaces `BriefingUpdateAsync`), but adding or removing a file on a section does not appear on G06.
- **m2. Some rows can never settle.** A `move` or `role` for a member who is revoked or not in Tracking ends in a note and no
  `Done` key (`SendUpdatePlan.cs:129-160`). The row stays ticked. "Send 1 change" does nothing, and the job is `done`.
- **m3. A removal is ticked by default.** `SendChangesDialog.tsx:67`. It revokes a person in a live game, and "added back" does
  not work (M6). The lock note ignores `lock.state` (`SendChangesDialog.tsx:113`): "X is sending this side right now" is shown for a stopped job.
- **m4. T5 and T11 compat details (PRs #46, #47).**
  - `POST /units` now refuses a name over 32 characters (`CommandEndpoints.cs:29`). That changes an existing route (rule 2). No
    installed app creates units, but the older web editor does.
  - The two new routes answer a bare 404 with no `error` and no `reason` (rule 4).
  - Rename accepts a duplicate sibling name. Roster import then merges the two by name (`FieldCoordDb`, `Program.cs:501-508`). The fake
    returns 409 `unitNameTaken`, which hides this.
  - Rename and role change work on an ended game.
- **m5. G05 in "one per squad" shows who is in the roster, not who checked in.** `GameDayService.cs:76-81` counts a squad as covered
  when its tracker is in Tracking's roster. #1207 asks for exactly that. But the footer says "Counts come from Tracking's check-in"
  (`GameDayPage.tsx:233`). On game day every squad with a sent tracker shows green when nobody has checked in. Fix the footer, or add
  a "checked in" count to the squad row.
- **m6. "Delete an empty plan" means no players.** `WithdrawService.cs:164-170`. A plan with an AO, many briefing sections, radio nets and
  staff is "empty". One typed name deletes it for good. PR #1262 deletes the files too. Show the counts in the dialog.
- **m7. Withdraw leaves the sender's write token live.** The revoke is queued for the sender's next sign-in
  (`WithdrawService.cs:116-120`). The token works on all of that person's games until then. S04 does not say so, and `tokensQueued` is not
  shown. PR #1283 covers a game that ends by itself.
- **m8. MCP update details.** A bad `choices` value is refused after the confirm token is spent (`SendUpdateService.cs:95`), so the
  yes is lost. The preview does not check it. The answer says `sent: true` for a job that is only queued
  (`SendUpdateMcpTools.cs:50`).
- **m9. Screenshots.** G05 (1440) and G06 (1440, 390) show the side chip "RECRUITING" for a side that is "in Tracking". The board says
  "IN TRACKING · SAT 09:00". The G06 shots have no briefing, point or conflict row (#1264 retakes the conflict row). The G06 shot is
  a fake with no `units.rename`, so the rename row is greyed.

## 4. Nits

- n1. `SendChangesDialog.tsx:157,176`: `later` can never be true (`SENDS_NOW` lists every kind), so "Sends in a later release" is dead code.
- n2. `DevGameDayController.cs:19` is `[AllowAnonymous]` and writes to the database. Only the environment check guards it. It is dev only.
- n3. The acceptance boxes in #1064 and #1067 to #1071 are all unticked on closed issues. #1065 and #1066 are open although their PRs
  are merged ("Part of"). Close them or list what is left.
- n4. #1072 to #1074 are open. Their airsoft-app PRs (#47, #48, #49) are merged. I did not check that they are deployed. Rule 7 and the
  issues ask for deploy first, with Hex's OK.

---

## 5. Acceptance by issue

| Issue | State | Result |
|---|---|---|
| #1064 changes and lock | closed | Lock met (one live job; first send and update share it). List met for the 7 fixture changes. Baseline of the first send is wrong in a race (M13). Greyed rows vanish (M5). |
| #1065 moves, adds, removals, roles | **open** | Not met. Removal by revoke and "never un-revoke" met and well tested. "A role change keeps the field move" and "conflicts shown" fail against the real Tracking (B1). Co-leaders (M7). Added-back (M6). |
| #1066 start, briefing, AO, points, rename | **open** | Start, AO, grid and base layer met (moved start moves the game and its code; test and fake agree). Briefing met after #1260. Points not met (M5). Rename not met (B2). Rename greyed without the feature: met. |
| #1067 MCP update mode | closed | Met. Preview comes from the screen's services. Write token, leader role, confirm token, caller's own token: met. Small items (m8). |
| #1068 withdraw, S04 | closed | Typed name, irreversible text, owner and co-leader, revoke queued, link closed, emails: met. Order before end (M3), circular stop (M4), update and reminder after withdraw (M1, M2). |
| #1069 G05 | closed | Nothing before game day: met on the server. Counts match Tracking: met for per-player. Walk-ups after an update (M12). Footer (m5). |
| #1071 T5 rename route | closed | Route merged and tested alone. Not met as a feature (B2). |
| #1072 T11 role route | **open** | Route merged. Planning uses it when `/meta` lists it, falls back otherwise: met. The route keeps unit and callsign. |
| #1073 T8 family tokens | **open** | Merged in airsoft-app #48. Not reviewed visually. Deploy not checked (n4). |
| #1074 T10 switcher | **open** | Merged in airsoft-app #49. Plain link, outside the router base: reads right. Deploy not checked (n4). |
| #1207 who runs Tracking | closed | One function feeds the mail, G03, G05 and the check. G05 shows roster presence (m5). MCP tool (#1220) sound. |
| #1075 this review | open | See section 7. |
| #1070 M1 release | **open** | Not started. Blocked by B1, B2 and the majors. |

Covers the whole M1 release (last criterion of #1075): I read the app text and the web source for path A. I found no mention of a
promoter or OPFOR on a path A screen in the M1d code (`SendChangesDialog`, `GameDayPage`, `DangerZonePage`). I did not walk C01 to C06.

## 6. What I checked and found sound

- **The lock.** One unique index: one job for each plan that is not Done (`SendJobService.cs`). An update and a first send share it.
  `StartAsync` says in words who holds it. An update refuses with `notSentYet` when there is no baseline. A first send is refused
  after a send or a withdraw (`SendJobService.cs:77-80`, M1C M2 fix, on master).
- **Revoke only what Planning sent.** A removal runs only when the key's person is in the saved baseline (`SendUpdatePlan.cs:135-139`).
  A walk-up and a marshal added in Tracking are not touched. The owner is skipped by wire id and by sender email. A co-leader who
  leaves the player list is not a removal (`SendDiff.cs:Removals`). A revoke that answers 409 is taken as done.
- **Nothing un-revokes.** Revoked members never go in a row, for adds, moves and roles. The fake brings a revoked member back on an
  import, so the tests would catch a slip.
- **Role changes keep a higher Tracking rank** unless Planning sent that rank. With `members.role` in `/meta`, the role goes by the T11
  route with no unit and no callsign. Without it, the import fallback is exposed to B1 only.
- **The baseline moves only for settled keys** for roster rows, the start and a unit rename (`Settle`, `DoneKeys` saved per part). A
  stopped update changes nothing in the baseline. A held move stays on the list. (Areas for the map and points settle whole: M5.)
- **The conflict is checked twice** (the dialog and again in the job, which reads Tracking's roster at run time and holds a move with
  no choice). Choice words are validated on the server.
- **T11 route.** Admin only, named rank only (`"7"` and `"-1"` refused), nobody raises their own rank, nobody sets or changes a rank
  above their own, the last admin stays, a revoked member gives 409. Test covers each. **T5 route.** Admin only, trimmed, 32
  characters, the same wire id, kind and parent, the old `GET units` shape, a push like create.
- **Withdraw rules.** The name is checked on the server and the web (case-insensitive). The Tracking calls come before the plan
  change. A second try finishes a half-done withdraw. Co-leaders may withdraw; delete is the owner's. The email can fail without
  undoing the end, and the result says so. A running or queued send blocks it.
- **MCP.** `send_to_tracking` (update), `withdraw` and `tracking_runners` refuse a read token on every write. Staff are checked
  before any wording. The first call writes only a confirm row. The token is bound to tool, plan, account, arguments and plan stamp,
  expires in 10 minutes and is spent atomically. They use only the caller's own stored sender token and say how to make it. Reading
  the runners setting needs no write token; setting it does and is confirmed.
- **G05 gating.** Before the plan's game day the server reads nothing from Tracking and sends no row and no count
  (`GameDayService.cs`). A failed read gives `unavailable` and no number. The per-side setting changes the unit of the page on the
  server, so the page draws no number it was not given.
- **Tracking compat (7 rules).** Rule 1 additive: met (two new routes). Rule 2 existing routes keep meaning: one change (m4). Rule 3
  absent fields: n/a. Rule 4 error and reason: met on the 400s and 409s, not on the 404s (m4). Rule 5 `/meta` name: met for both
  (`units.rename`, `members.role`), and Planning greys or falls back when it is missing. Rule 6 contract tests: met for `/meta` and
  for the old `GET units` shape; missing for the roster `unit` field (B1, B2). Rule 7 server before apps: met (web only), deploy not
  checked.
- **Screens at 390.** G06 at 390 has no horizontal scroll, readable text and tappable buttons.

## 7. What must happen before release

1. B1 and B2: make Planning read the unit by id, fix the fake to match the real routes, add the roster contract tests in
   airsoft-app, and decide the T5 and field-move label fix on the server side. Retest G06 with a real Tracking build.
2. M1 to M4: one test each (R3, R11, R4, R9 are the failing cases).
3. M5 to M7 and M10: code fixes with a test each (R5, R13, R10, R14, R12).
4. M8, M9, M11, M12: copy and read fixes. Retake G06 and G03 after M11.
5. M13: decide how the first send saves its baseline.
6. Decide m5 with Hex: show roster presence or check-in on G05 in the default setting.
7. Merge the open review-fix PRs that this milestone depends on (#1256, #1260, #1276, #1278, #1283, #1284), then retest one real
   first send, one update and one withdraw, not the dev seed.

## 8. Throw-away tests I ran (not in this PR)

| Name | Where | Result |
|---|---|---|
| A1 `Field_move_and_rename_leave_the_roster_unit_label_stale` | airsoft-app, real Tracking code | Passes as written: both label assertions hold. This proves B1 and B2 at the source. |
| R1 field move not seen as a conflict | Planning, fake changed to the real route | Fails: 0 conflicts; the update writes `2nd Platoon`. |
| R2 role by import undoes a field move | same | Fails: the player is back in `1-1 Viper`. |
| R3 update after withdraw | Planning | Fails: 202, job queued. |
| R4 failed end leaves the order | Planning, `POST end` 500 | Fails: orders 1 to 2, game `Scheduled`. |
| R5 new point resends a changed point | Planning | Fails: two "Rally point" copies, list empty. |
| R6 callsign after rename brings back the old unit | Planning, `units.rename` | Fails: unit "1-2 Cobra" exists again, player in it. |
| R7 move into a squad renamed in the same update | Planning | Fails: job `stopped`, "already exists next to". |
| R8 walk-ups after an update | Planning, game day | Fails: 5 before, 0 after. |
| R9 stopped first send | Planning | Fails: withdraw 409 and delete 409. |
| R10 removed co-leader | Planning | Fails: still `FactionLeader`, no G06 row. |
| R11 reminder after withdraw | Planning, scheduler tick | Fails: "map reminder sent to 1 players". |
| R12 review with Tracking down | Planning, `GET roster` 500 | Fails: 503. |
| R13 added-back player | Planning | Fails: stays revoked, row stays. |
| R14 co-leader added after the send | Planning | Fails: no G06 row, not in Tracking. |
