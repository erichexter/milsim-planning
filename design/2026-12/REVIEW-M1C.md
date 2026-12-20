# M1c "Send to Tracking": independent adversarial review (release gate, #1063)

Reviewed: `master` at `1f42c09`. Milestone issues #1048 to #1062, and the merged PRs #1175 to #1218 that touched them. In
`erichexter/airsoft-app`: PRs #43 (end time and zone), #44 (Planning link) and #45 (help page), and the real roster import in
`services/FieldCoord.Api/Program.cs:459-606`. I read the M1c boards (G01 to G04, G09) and the builders' screenshots
(`m0-screens`: G01, G01-merge, G05; `m1-screens`: G02, G02B, G03), BUILD-PLAN 3.1, 3.3, 4 and 6.4, README section 2 and 3, REVIEW-M1A
and REVIEW-M1B. I did not build any of this milestone.

Method: I read the code behind every Send route, the scheduler, the executor, the token service and the MCP tools. Then I wrote
throw-away integration tests against the real app and a real Postgres (`nice -n 10`, one test process at a time). The tests are not in
this PR. **Proven** means the test failed the way the finding says. **By reading** means I did not run it, and I give the lines. I ran
no Vitest or Playwright.

## Verdict

**FAIL. Two blockers and eleven majors. Do not turn on Send to Tracking in production as built.**

- The send pipeline is careful in its core. Every part reads Tracking before it writes. Leaders-only points and zones never leave.
  The token is sealed, never logged and never returned. The MCP confirm step is sound (section 6).
- But the deploy cannot run it (B1). Nobody can be a squad leader, so every leader reaches Tracking as a Soldier (B2). The first send
  never sends the briefing (M1). A second send is not refused (M2). Two links that Planning sends are wrong (M5).
- Several screens say something that is not true (M3, M6, M10, m1).

Counts: **2 Blockers, 11 Major, 11 Minor, 5 Nits.**

Tracking compat rules (the seven rules): PRs #43, #44 and #45 follow them (additive, optional fields, `/meta` feature names,
readable `reason`). Planning asks `/meta` before it sends the new fields (`SendJobExecutor.cs:230,408,446-455`). The gap is delivery:
none of the three is deployed (M11).

---

## 1. Blockers

### B1. As deployed, nobody can send: three settings are missing, and the key ring has no home (#1049, #1051, #1055)

- **Problem:** `deploy/wolf-prime/compose.yml:46-54` sets no `DataProtection__KeysPath`, no `Send__Enabled`, no `Send__AppStoreUrl` and no
  `Send__PlayStoreUrl`. It mounts no volume for keys. `appsettings.Production.json:5-7` sets `RequirePersistentKeys: true`. So in
  production, sealing the sender's token refuses with 503 `keysNotPersisted` (`Send/SenderTokenProtector.cs:53-57`). The dev
  `docker-compose.yml:71` has the setting. The deploy file does not. `deploy/wolf-prime/README.md` and `planning.env.example` name none
  of the four.
- **Why it matters:** If someone sets `KeysPath` to a folder inside the container, each `publish.sh` run (which recreates the container)
  makes every stored token unreadable. Every scheduled send then goes on hold with nobody watching. The key ring is a secret. It
  belongs in a backup that is not the database backup (`SenderTokenProtector.cs:15-18`). `backup.sh` does not copy it.
- **Related:** The store links are read only at the last part (`SendJobExecutor.cs:700`). Without them, a full game is already in
  Tracking when the send stops. G01 has no row for it (see M10).
- **Fix:** Add the keys volume and `DataProtection__KeysPath` to `compose.yml`, and add the key folder to a backup that is not the
  database's. Document the four settings in the deploy README. Add a deploy check that `/api/plans/{id}/send/token` answers 201 after a
  container recreate.

### B2. Nobody can be a squad leader or platoon leader, so every leader reaches Tracking as a Soldier (G09 row 5; #1051, #1207) (carried from REVIEW-M1B B2, not fixed)

- **Problem:** I searched production code at `1f42c09`. The only assignment of `EventPlayer.UnitRole` is `Data/DevSeed.cs:133`. No route,
  import or tool writes it. `TrackingSendPlan.Role` (`Send/TrackingSendPlan.cs:55-56`) reads it, so every row goes out as `Soldier`.
- **Effect on M1c:** G09 row 5 ("callsign, unit, role") sends no role above Soldier to anyone. The per-side setting "who runs
  Tracking" (#1207) reads the same field (`Send/TrackingRunnersPolicy.cs:47-52`), so the default setting has no leader to find (see M8).
  The tests build leaders with `NewPlayerAsync(..., UnitRole.SquadLeader)` and `SendFixture.cs:57`, so they hand themselves the one
  thing the product never makes.
- **Fix:** As in REVIEW-M1B B2. Then add one test that makes a leader only through the API and checks the Tracking role in the game.

---

## 2. Major

### M1. The first send never sends the briefing, and its own text says why wrongly (G04, G09 row 8; #1051; README step 5) (carried from REVIEW-M1B M1)

- **Problem:** `SendJobExecutor.cs:174-175` skips the briefing step for every first send, with the detail "No sections are marked for
  Tracking yet." That text is false when sections are marked. Only a later "Send update" calls `PutBriefingAsync` (`:295-305`), and it
  always passes `[]` for files. The board G04 shows "Event briefing: 6 sections, 2 files" in the first send. README step 5 and #1051
  ("game, co-leaders, units, roster, map, **briefing**, first order") say the same.
- **Why the test is green:** `HandoffContractTests.cs:367` asserts the defect. It says the first send must carry no briefing. G02 (`SendPage.tsx:230`) tells the leader "the offline map, roster and Event briefing live in BLUFOR
  Tracking". After the first send, they do not.
- **Fix:** Send the marked sections and files in the first send, or change README, G04, G09 row 8 and #1051 to say "second send" in the
  same PR. Write the real reason in the skipped text.

### M2. A second send is not refused after the side is in Tracking or after it is withdrawn (#1051, #1052)

- **Proven (R1):** After a send is `done`, `POST /api/plans/{id}/send` answers 202 and makes a second game in Tracking.
- **Problem:** The lock holds only for a job that is not `Done` (`Send/SendJobService.cs:74,360`). `StartAsync` (`:62-123`) never looks at
  `PlanStatus.InTracking`, `Ended` or an earlier `Done` job. The web page hides the button, because a finished job shows the progress
  screen (`SendPage.tsx:48`). A script, a second tab or the MCP tool `send_to_tracking` has no such guard.
- **What happens:** A second game, a second walk-up code, and a changed baseline for G06. A withdrawn plan comes back as `InTracking`
  (`SendJobExecutor.cs:131`). By reading: after a withdraw, the old game is `Ended`, so it is not in `KnownGamesJson`
  (`SendJobService.cs:100`, from `OwnedGamesAsync`, which drops ended games). The send then "adopts" the ended game (same name, start and owner; `:391-393`) and writes into it.
- **Fix:** Refuse a first send when a `Done` first-send job exists (409 `alreadySent`), and when the plan is `Ended`. Add a test for both.

### M3. A send into an owned game lowers and overwrites a co-leader, and the screen says "Nobody gets a lower role" (G01 merge; #1053; BUILD-PLAN 3.1 step 7)

- **Proven (R3):** A game the sender owns has ATLAS (a confirmed co-leader) as `Marshal`, callsign "FIELD-ATLAS", unit "1st Platoon".
  After the send, ATLAS is `FactionLeader`.
- **Problem:** The co-leader import (`SendJobExecutor.cs:421-425`) builds its rows by hand, with unit `null` and a new callsign, and does
  not use `TrackingSendPlan.MergeRoster` (`TrackingSendPlan.cs:124-150`), which keeps higher roles. Tracking's import always overwrites
  role, callsign and unit for an existing email (`airsoft-app Program.cs:493-516`). So role, unit and callsign are all lost.
- **Screen claim:** `SendPage.tsx:335` says "Your own row is not changed. Nobody gets a lower role." The merge preview counts only the
  player rows (`SendCheckService.cs:132-135`), so it shows no sign of this change.
- **Fix:** Send the co-leader rows through `MergeRoster` too, count them in the preview, and add the assertion to #1053's test.

### M4. A stopped send holds the side for good when its sender leaves the staff (#1052)

- **Proven (R4):** A co-leader's send stops at "units". The owner removes that co-leader. Then the owner's retry answers 403, "cancel"
  answers 409, and a new send answers 409 "...send stopped... can retry it". No route is left.
- **Problem:** Only a *scheduled* send moves to a new owner or can be cancelled (`SendJobService.cs:210,274`;
  `Staff/StaffService.cs:247` queues the token and does not touch the job). Retry needs the sender (`:307`). The unique index keeps
  one live job. The person named in the message is no longer staff.
- **Fix:** On staff removal and on a hand-over, let the owner take a stopped job, as `ConfirmSenderAsync` does for a scheduled one.
  Or let the owner cancel a stopped job that made no game. Say so in the 409 text.

### M5. Two links that Planning sends are wrong with the deployed base URL (G07, G02, T3; #1061, #1054) (carried from REVIEW-M1B m15)

- **Proven (R2):** With `Planning__PublicBaseUrl: https://blufor.hexception.com/plan` (`deploy/wolf-prime/compose.yml:53`), the
  `planningUrl` in `POST /events` is `https://blufor.hexception.com/plan/plan/plans/{id}`.
- **Problem:** `SendJobExecutor.cs:450` adds `/plan/plans/` to a value that already ends in `/plan`. The string still starts with
  Tracking's prefix, so Tracking accepts it and shows a link that gives a 404. The reminder email has the same fault:
  `SendScheduler.cs:136` builds `…/plan/airsoft/help/download-map`, which is not a real path (the help page is at `/airsoft/help/…`).
- **Why the tests are green:** `SendPlanningLinkTests.cs:15` uses the root `https://blufor.hexception.com`, not the deploy value.
- **Fix:** Pick one meaning for `PublicBaseUrl` (REVIEW-M1B m15) and use one helper. Test with the value in `compose.yml`.

### M6. The walk-up code is made, then thrown away. The leader can never see it (G03, G02; #1055, #1056)

- **Problem:** Planning makes the invite-kind code (`SendJobExecutor.cs:708`). Tracking returns the code and its join link once
  (`Send/TrackingApiModels.cs:111`). Planning keeps only the id, the size and the expiry (`:709-712`), and the comment at `:692` says "the
  code itself is not kept". Tracking lists only the last 4 characters (`airsoft-app JoinCodes.cs:416`). So nobody can read the code.
- **Board:** G03 shows `…/join?c=K7MP-2RQX` with a copy button. The build shows a 4-character hint and says "Tracking shows the code once,
  when it is made, so Planning cannot show it again" (`TrackingPage.tsx:182-185`). That is wrong: Planning is the one that made it.
  Walk-ups are 10% of the roster (G01 row "Walk-up code fits"). They have no way in.
- **Fix:** Keep the join link sealed like the token (`SenderTokenProtector`), show it on G03, and drop the sentence. Or drop the code
  from the send and from G01, G02 and G09 row 11.

### M7. Planning's email goes to people with no confirmed account, but README and G02 say "confirmed players" (#1055; README step 7; G02)

- **Problem:** README step 7: "Planning's own email to each confirmed player". Board G02: "Our email to the 141 confirmed players". The
  code mails every person on the side who has an address (`Send/PlayerEmailService.cs:56`). Ticket-export people who never joined
  get it too. BUILD-PLAN 6.4 says of the import: "nobody is emailed unless ticked". The check says only "Sent as players with no role"
  (`SendCheckService.cs:181-183`) and does not say they are mailed. G03 counts them as "Email not confirmed yet" and in the G03 shot 3 of 4
  people in the game are in that group.
- **Fix:** Decide. Either mail confirmed players only (and keep the others as rows with no mail), or change README, G02 and the check
  row to say all addresses are mailed. A person who gave their address to a ticket seller should not get a BLUFOR mail they did not
  ask for.

### M8. By default no player gets the app mail, and marking a tracker does not mail them (#1207; G03, G05)

- **Problem:** The default is `OnePerSquad` (`Data/Entities/FactionPlan.cs:132`). It mails the app links only to squad leaders and
  marked trackers (`Send/TrackingRunnersPolicy.cs:47-52`). With B2, there are no leaders. A tracker can be marked only on G03 and G05,
  after the send (`web/src/components/MarkTracker.tsx`). G01's row "squads with no tracker" links to the roster, which has no such
  control (`SendCheckService.cs:235`). So everybody gets the "app is optional" mail, and each row is stamped as sent
  (`PlayerEmailService.cs:77-83`). `MarkAsync` (`TrackingRunnersService.cs:46-55`) changes a flag and mails nobody. The tracker gets the
  app mail only if the leader finds "Resend our email to one player" and picks them.
- **Fix:** Put "mark a tracker" on G01 before the send. When a leader marks one after it, offer to mail that person. Fix B2.

### M9. The sender's write token is never revoked when the game ends by itself (#1049; BUILD-PLAN 3.1 step 7)

- **By reading:** `ReasonGameEnded` has one caller: `Plans/WithdrawService.cs:121`. Nothing watches the game's state or the end date. A side
  that plays, ends in Tracking and is never withdrawn keeps a live `write` token for the leader's whole Tracking account. The token
  has no expiry (BUILD-PLAN 3.1) and it is account-wide, not limited to the game. BUILD-PLAN says Planning "revokes the token at the owner's
  next sign-in after the game ends".
- **Fix:** At the leader's next sign-in (`AccountController.cs:41`), queue a revoke for each token whose plan has an end date in the
  past, or whose game G03 read as `Ended`. Add a test with the fake clock.

### M10. The last part can fail after a full game is in Tracking, and the stopped screen says nobody was told (G04; #1052, #1055)

- **Proven (R5):** With no `Send:AppStoreUrl` or `Send:PlayStoreUrl` (the deploy file has none), `GET …/send/check` answers
  `canSend: true`. The send then builds the whole game and stops at "Emails and walk-up code" (`SendJobExecutor.cs:700`).
- **Wrong claim:** A stopped send says "Players have not been told yet" (`SendPage.tsx:444`) and "Players have not seen anything yet, so
  they do not need to download again" (`:486`). The existing test `SendEmailTests.cs:171-189` shows the part can stop after 3 of 4 mails
  went out. Then the heading is false.
- **Fix:** Add a required row to G01 for the store links. Make the stopped text depend on the step: say "N players were emailed" when
  the emails part is the one that failed.

### M11. The Tracking half and the acceptance tests are not delivered (#1059, #1060, #1061, #1062)

- **Problem:** #1060, #1061 and #1062 are open. Each says "merged **and deployed** with Hex's OK". PR #45 says "Deploy needs Hex's OK. Not
  done". So no 1.0.4-era server has `events.endsAtTimeZone`, `events.planningLink` or the help page. Planning sends nothing for T2 or T3
  until it does (correct), but nothing proves it works against the real server.
- **#1060:** "First order text links the page" is not met. `TrackingSendPlan.cs:12` is plain text. The G02 board has the link "Help page:
  download the map before you go"; the build's dialog has none (`SendPage.tsx:229-236`).
- **#1059:** The G09 check reads back through `FakeTrackingGame`, a fake that the same team wrote. R3 shows the fake follows Tracking's
  import rules, which is good. But no test runs Planning's client against `FieldCoord.Api` itself. The acceptance test says "checked on
  the Tracking side with Tracking's own GET routes". The manual checks (a 1.0.2 and a 1.0.3 app join and play; 1.0.4 reads the briefing
  offline) have no record. #1059 is open.
- **Fix:** Run the contract suite once against a real `FieldCoord.Api` build (in airsoft-app CI, or a Testcontainers run here). Deploy
  T2, T3 and T7 with Hex's OK. Link the help page in the first order.

---

## 3. Minor

- **m1. The G01 preview says the end time and zone "stay in Planning" even when they are sent** (`Send/SendCheckService.cs:331`;
  `FactsRow` detail has the same words). `SendJobExecutor.cs:408` sends them when `/meta` lists T2. The copy is static.
- **m2. G03 has no "Remind players to download the map" card and no "Send the reminder again"** (board G03 bottom). The reminder can be
  ticked only when a send is scheduled (`SendPage.tsx:238`), and not at all for "Now". `TrackingPage.tsx` has no reminder code.
- **m3. G02 differs from its board:** no help link, no pack size ("about 1.5 MB"), no "141 confirmed players" count, no walk-up line
  (`SendPage.tsx:222-246`). The 390 shot (`m1-screens/G02-390.png`) matches the build, not the board.
- **m4. The contract table is stale:** row 2 says "Tracking has StartsAt only". Row 18 says "#1070 (Tracking T3 is not built)"
  (`HandoffContractTests.cs:35,51`). T2 and T3 are merged, and `SendEndTimeTests` and `SendPlanningLinkTests` cover them. Row 17 points at a
  different suite. Three rows have no test named in the table.
- **m5. Status chip claims:** G02B at 390 shows "SENDING" for a send that is on hold and has not started. The G03 shot shows
  "RECRUITING" in the header above "IN TRACKING". The shots come from the dev seed and not from a real send. Check one real send.
- **m6. No G04 image exists in the repo** (#1052 asks for G04 at 1440 and 390). `screens.spec.ts:1285` has the test; its output is not
  committed. #1054 is still open although its criteria look met (PR #1198 did not say `Closes`).
- **m7. The player mail names the start time with no zone** (`Send/PlayerEmailService.cs:143`): "Saturday December 12, 09:00".
- **m8. A co-leader who is also on the roster loses their unit.** `SendRosterRows.cs:34` skips staff rows, and their `FactionLeader` row
  has unit `null` (`SendJobExecutor.cs:425`).
- **m9. A scheduled send starts at once when the date moves earlier than the old evening, or after the game started**
  (`SendScheduler.cs:87`, `due <= now`). By reading. `ParseWhen` refuses such a time at the start (`SendJobService.cs:162-163`) but
  the scheduler does not.
- **m10. A slow Tracking holds G03 for up to 60 s.** `TrackingStatusService.cs:105,111` makes two reads with the 30 s client timeout
  (`Program.cs:79`). Planning's own numbers show only after both. By reading. A shorter timeout for reads would keep the page useful.
- **m11. The MCP plan stamp does not include Tracking.** `McpConfirm.PlanStampAsync` covers Planning rows only. A merge preview of an
  owned game can be out of date at confirm time. Low risk: the send re-reads Tracking.

## 4. Nits

- n1. The stopped text says "The invites and the first order go out when every part is in" (`SendPage.tsx:450`). The first order goes
  before the emails (`SendJobExecutor.cs:37-45`).
- n2. `SendJobService.cs:11-12` has two `<summary>` blocks on one record.
- n3. `SendCheckService.cs:63-66` still describes G01's "Event briefing" row as left out; M1 says the send leaves it out too.
- n4. `HandoffContractTests.cs:152` says "seventeen rows" but counts at least 17 with a different set than the table now lists.
- n5. An unconfirmed row sent as Soldier can be claimed by whoever registers that address first in Tracking. The plan accepts this
  (Q18, `Program.cs:371-375` in airsoft-app). Say it once on G01.

---

## 5. Acceptance by issue

| Issue | State | Result |
|---|---|---|
| #1048 Tracking client | closed | Met. Typed, loopback, caps checked first, retry only on a 500 from `POST /events`. |
| #1049 sender token | closed | Met in code and tests (sealed, never logged or returned, 50 cap, queued revoke). Not met in the deploy (B1). Revoke at game end is missing (M9). |
| #1050 G01 check | closed | Met, but copy lags (m1) and no check row for the store links (M10). 1440 and 390 shots exist. |
| #1051 persisted job | closed | Not met for the briefing (M1). Retry and restart are met. |
| #1052 G04 failures | closed | Met for read-back and lock. Stuck lock (M4). No G04 shot (m6). Stopped copy false in one case (M10). |
| #1053 owned game merge | closed | Owner row never written: met. "No role lowered" not met for co-leaders (M3). |
| #1054 schedule | **open** | Criteria look met. Time zone, date move, hold and takeover are tested. Reminder card missing on G03 (m2). Close it or say what is left. |
| #1055 player email, walk-up | closed | "Email only after every step": met. Code is lost (M6). Mail scope differs from the spec (M7). |
| #1056 G03 | closed | No "signed in" count before game day: met. Walk-up code missing (M6), reminder card missing (m2). |
| #1057 `get_send_readiness` | closed | Met. Reads the same check as the screen. |
| #1058 `send_to_tracking` | closed | Met. Preview, confirm, write token, caller's own token. |
| #1059 G09 contract test | **open** | Not met: fake only, three rows without a test, no manual app checks (M11, m4). |
| #1060 T7 help page | **open** | Page merged, not deployed, not linked from the first order (M11). |
| #1061 T3 link | **open** | Merged, not deployed. Planning's link is wrong with the deployed URL (M5). |
| #1062 T2 end time | **open** | Merged, not deployed. Planning sends end and zone only when `/meta` lists it: met. |

## 6. What I checked and found sound

- **Leaders-only content.** `PointsAsync` drops `LeadersOnly` points and zones before anything reads the list
  (`SendJobExecutor.cs:589-590`). Platoon and squad zones are held back because Tracking zones have no audience. A point for an empty
  unit is held. `SendJobTests` plants "Leaders cache" and "Leaders zone" and reads every request body. Co-leaders-only briefing sections
  are filtered in `BriefingUpdateAsync` and in `SentState`. The roster rows hold only email, callsign, unit and role: no name, no ticket
  number, no answer to a join question.
- **People who hold no place.** Rows need `OnTheSide` and an address (`SendRosterRows.cs:21`). Waitlisted, waiting, declined and
  unclaimed places never go. Revoked people in a target game are never un-revoked (`TrackingSendPlan.cs:138`).
- **Retries and idempotency.** Every part reads Tracking before it writes. Units match by (kind, parent, name), points by what
  they are, zones by shape, and the game by name, start and "not known before". The first order has a client id. Emails keep one row per player and a
  retry skips the ones sent (`PlayerEmailService.cs:61-67`). The walk-up code id is saved before the mails go. I did not find a way to
  double a unit, a point or an email by a retry. The one real doubling path is M2.
- **The sender's token.** Sealed with Data Protection, bound to plan and account (`SenderTokenProtector.cs:23-25`). `TrackingToken` prints
  as "[Tracking token]" and its JSON writer throws. Only `OpenAsync` returns it, for the job. No response, log line, activity row or
  exception text holds it (`SenderTokenTests.cs:453`). An API token cannot make, read or revoke one. Removal of staff, a hand-over, a
  takeover and a withdraw all queue a revoke. A scheduled send moves to the new owner and holds until they confirm.
- **Scheduled sends.** The time is worked out from the plan each time, in its IANA zone, so a moved date moves the send
  (`SendSchedule.cs`). A DST gap moves forward. A picked time is a fixed instant. The tick re-runs the required check and holds with a
  reason, mails the sender once, and clears by itself.
- **Per-side "who runs Tracking".** One function (`TrackingRunnersPolicy.Runs`) feeds the mail, G03 and the check. The "optional" mail
  names no internal setting.
- **MCP.** `send_to_tracking` refuses a read token, a player and a stranger. The first call writes only a confirm row. The token is bound
  to tool, plan, account, argument hash and plan stamp, lasts 10 minutes and is spent atomically (`McpConfirm.cs`). A side that is not
  ready gets no token. A bad time is refused before any token exists. The assistant uses only the caller's own stored token and gets a
  clear message when there is none.
- **Tracking compat.** The Tracking PRs add optional fields and nullable columns, list a `/meta` feature, return a `reason`, and add
  contract tests. Planning does not send the new fields unless `/meta` lists them.
- **Tracking down.** A refusal on the check page leaves the page usable ("only a new game is offered"). A stopped part says "BLUFOR
  Tracking did not answer. Nothing was lost. Retry the failed part", and the retry adopts a game whose answer was lost
  (`SendJobTests.cs:376,400`). G03 shows Planning's own counts when the read fails.
- **Screens at 390.** G01, G02, G02B and G03 at 390 have no horizontal scroll, readable text and tappable buttons. The G01 tab row
  clips "Send" off the right edge, as it does for the other tabs (a scroll row).

## 7. What must happen before release

1. B1: add the key folder, the keys volume and the four settings to the deploy, and back the keys up.
2. B2: make unit leaders real (REVIEW-M1B B2), then re-check the roles that reach Tracking.
3. M1 to M6 and M10: code and copy fixes with a test each. R1 to R5 in my throw-away tests are the failing cases.
4. M7: decide who gets the mail. Fix the text in the other place.
5. M9: revoke at game end.
6. M11: run the contract suite against a real Tracking build. Deploy T2, T3 and T7 with Hex's OK.
7. A retest of the changed screens with one real send, not the dev seed.

---

## 8. Re-check after the fixes (2026-12-08, #1063)

Checked on `master` at `fc2d10d`. Build lane T did this check. Lane T did not build M1c and did not write sections 1 to 7.

### 8.1 Every Blocker and Major has a merged fix

| Finding | Issue | Fix PR | Status |
|---|---|---|---|
| B1 deploy cannot send | #1267 | #1276 | Fixed on master. Key folder bound, `Send__Enabled` set, health is red with no key folder. Not deployed (see 8.4). |
| B2 nobody can be a leader | #1247 | #1256 | Fixed. Staff set squad and platoon leaders through the API and MCP. |
| M1 first send skips the briefing | #1249 | #1260 | Fixed. The first send carries the marked sections and their files. |
| M2 a second send makes a second game | #1268 | #1277 | Fixed. 409 `alreadySent` after a done send, 409 `planEnded` after a withdraw. |
| M3 a co-leader is lowered | #1269 | #1278 | Fixed. Co-leader rows go through `MergeRoster` and keep role, callsign and unit. |
| M4 a stopped send locks the side | #1268 | #1277 | Fixed. The owner can cancel a stopped send whose sender left the staff. |
| M5 `/plan/plan/` links | #1270 | #1279 | Fixed. One helper, `Infrastructure/PublicUrls.cs`, tested with the deploy value. |
| M6 walk-up code thrown away | #1271 | #1280 | Fixed. The join link is kept sealed and G03 shows it. |
| M7 mail to unconfirmed people | #1272 | #1281 | Fixed. Only confirmed players get mail. A resend to an unconfirmed player gets 409. |
| M8 no app mail by default | #1272 | #1281 | Fixed. G01 lists squads with no tracker before the send. A late mark offers the app mail. |
| M9 token not revoked at game end | #1273 | #1283 | Fixed. The next sign-in queues a revoke when the plan is Ended or its end date has passed. |
| M10 check passes with no store links | #1274 | #1284 | Fixed. A required G01 row. G04 says how many players were emailed. |
| M11 no test against real Tracking | #1306 | #1307 | Partly. The contract suite runs against a real Tracking build. T2, T3 and T7 are not deployed (see 8.3). |

### 8.2 Each fix bites

Method: I broke the fixes for B1 to M10 on purpose in one working tree. Then I ran the regression test of each fix. I did not commit the broken code.

| Finding | Code broken on purpose | Test that went red |
|---|---|---|
| B1 | `HealthController`: `keysOk` always true | `SenderTokenTests.Health_is_red_when_production_requires_keys_and_there_is_no_folder`, `…Health_is_green_with_a_writable_key_folder_and_red_when_the_folder_cannot_be_written` |
| B2 | `HierarchyService`: save `UnitRole.Player`, not the role asked for | `UnitRoleTests.A_squad_leader_made_through_the_API_gets_a_leaders_rights`, `…A_platoon_leader_made_through_the_API_is_sent_as_PlatoonLeader` |
| M1 | `SendJobExecutor`: skip the briefing on a first send (the old code) | `HandoffContractTests.The_first_send_carries_the_marked_briefing_and_its_files_and_names_the_version` |
| M2 | `SendJobService.StartAsync`: no `planEnded` or `alreadySent` check | `SendJobTests.A_second_send_is_refused_after_the_side_is_in_Tracking_and_makes_no_second_game`, `…A_withdrawn_side_cannot_be_sent_again_and_no_ended_game_is_adopted` |
| M3 | `SendJobExecutor`: `keepNameAndUnitOnHigherRole: false` for co-leaders | `SendMergeTests.A_co_leader_who_is_higher_in_the_owned_game_keeps_role_callsign_and_unit` |
| M4 | `SendJobService.StrandedAsync`: always null | `SendJobTests.A_stopped_send_whose_sender_left_the_staff_is_cancelled_by_the_owner_and_the_side_can_send_again` |
| M5 | `PublicUrls.PlanPage`: add `/plan` again | `PublicUrlsTests.The_plan_page_and_join_page_have_one_plan_prefix_with_the_deploy_value` |
| M6 | `SendJobExecutor`: keep no join link | `TrackingStatusTests.The_walk_up_code_shows_its_use_expiry_and_the_join_link_the_send_kept` |
| M7 | `PlayerEmailService`: no confirmed-only filter | `SendEmailTests.A_person_whose_email_is_not_confirmed_is_in_the_game_but_gets_no_mail_and_a_confirmed_one_does` |
| M8 | `TrackingRunnersService`: no G01 coverage | `TrackingRunnersTests.G01_can_list_the_squads_with_no_tracker_and_the_confirmed_people_to_mark_before_any_send` |
| M9 | `SenderTokenService`: do not call `QueueEndedGamesAsync` | `SenderTokenTests.A_game_whose_end_date_has_passed_loses_the_senders_token_at_their_next_sign_in`, `…A_side_marked_Ended_loses_the_senders_token_even_without_an_end_date` |
| M10 | `SendCheckService.StoreLinksRow`: always ok | `SendEmailTests.Without_the_store_links_the_send_is_refused_before_it_makes_a_game`, `SendCheckTests.A_missing_or_unsafe_store_link_blocks_the_send_and_nothing_is_built` (5 cases) |

With the breaks: 21 of 21 tests failed. On clean `master`: 21 passed. One limit: all breaks were in one tree, so a test could go red from a break that is not its own. Each test is in a different service from the other breaks, so I think this is not the case.

I did not break M11. The suite is in `MilsimPlanning.TrackingContract.Tests`. Its workflow `tracking-contract.yml` is green on master (`5f914ce`, 2026-12-08).

### 8.3 Milestone issues

#1048 to #1058 are closed. #1054 was closed after the audit on `1db5442`. All 11 fix issues (#1247, #1249, #1267 to #1274, #1306) are closed. Four issues stay open, each for a reason a lane cannot remove:

| Issue | What is left | Owner |
|---|---|---|
| #1059 G09 contract test | The real-Tracking suite exists (#1307). The manual checks on a 1.0.2 and a 1.0.3 phone app are not recorded. No G09 shot (G09 is an API map, not a screen). | A tester with a phone |
| #1060 T7 help page | Not deployed in Tracking. The first order is still plain text (`TrackingSendPlan.cs:12`): it does not link the help page. | Hex (deploy OK); a lane for the link |
| #1061 T3 Planning link | Merged in airsoft-app #44. Not deployed. Planning's link is right since #1279. | Hex (deploy OK) |
| #1062 T2 end time | Merged in airsoft-app #43. Not deployed. Planning sends the fields only when `/meta` lists them. | Hex (deploy OK) |

### 8.4 Production

Production still runs the go-live release (see `reviews/m0-review.md`, MA1 and MA2). So B1's fix and every other fix above are on master only. Sending stays off in production until the next release with Hex's OK. After that release, check that health reports `keys: ok`.

### 8.5 Tracking compat

The fix PRs in 8.1 change nothing in `airsoft-app`. #1307 reads a pinned Tracking build and does not change it. The seven rules have nothing new to check.

### 8.6 Screenshots of every M1c board

The shots are in `design/2026-12/m1c-screens/`: G01, G01R (the "Who runs Tracking" row), G02, G02B, G03 and G04, each at 1440 and 390. I took them with the harness (`pnpm shots`) against a local stack of `fc2d10d`. All 12 harness tests passed. G04 had no shot before (m6). G09 is an API map and has no screen.

I held each shot next to its board. Differences:

| Board | Difference | Status |
|---|---|---|
| G01 | The preview has no "Event briefing" row. Since #1260 the first send carries the briefing, so the preview leaves out a part that is sent. The class comment (`SendCheckService.cs:63-65`) still says the briefing is left out. | New. Minor (m12). Was n3. |
| G01 | "The end time and the time zone stay in Planning" is static. | Known: m1. |
| G01 | No "Squads with no tracker yet" block. It shows only when a squad in Planning has no leader or tracker, and this seed did not bring it up. `SendPage.test.tsx` and `TrackingRunnersTests` cover it. | Not seen on screen. |
| G02 | No help link, no pack size, no player count. | Known: m3. |
| G02B | The status chip says "SENDING" for a send on hold. | Known: m5. |
| G03 | "No walk-up code is live". The harness puts Raven in Tracking from the database, not by a real send, so there is no sealed link. `TrackingPage.test.tsx` covers the link (M6). | Not a defect of the build. |
| G03 | No "Remind players to download the map" card. The chip above "IN TRACKING" says "RECRUITING". | Known: m2, m5. |
| G04 | "The invites and the first order go out when every part is in". The first order goes before the emails. | Known: n1. |

No difference is a Blocker or a Major. No shot shows leaders-only data. I looked at every 1440 shot, and at G02B, G03 and G04 at 390. In those three, the text fits the width.

### 8.7 Where this file is

The issue names `design/2026-12/reviews/m1c-review.md`. The review was merged as `design/2026-12/REVIEW-M1C.md` in #1266, next to the other milestone reviews. I kept it here, as the M1a re-check did.

### 8.8 Gate criteria (#1063)

- [x] The reviewer is a different session from the builders.
- [x] This file lists Blockers, Majors, Minors and Nits with issue numbers and file:line evidence.
- [ ] Every Blocker and Major fixed: B1 to M10 are fixed on master, and each fix bites (8.2). M11 is partly open: T2, T3 and T7 need a deploy with Hex's OK, and #1060 needs the first-order link.
- [ ] All milestone issues closed or moved: #1059 to #1062 are open, each with its reason (8.3).
- [x] Screenshots of every M1c board at 1440 and 390, checked against the boards (8.6).
- [x] Tracking compat: no fix PR changes Tracking (8.5).
