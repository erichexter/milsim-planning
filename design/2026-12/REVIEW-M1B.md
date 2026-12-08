# M1b "Organize, brief, map, radio": independent adversarial review (release gate, #1047)

Reviewed: `master` at `0b1aec7` (PR #1223, CI green). Milestone issues #1020 to #1046 and the merged PRs that touched
them (#1157 to #1189 for the Planning side). In `erichexter/airsoft-app`: PRs #41, #42, #50 and #52, checked against the
seven rules in `design/1.0.3/API-COMPAT-PLAN.md` (the file is in that repo, not in this one). I read the M1b boards
(`boards/`), and the builders' screenshots: `m0-screens`, `m1-screens`, and the `board-screenshots` CI artifact of
2026-12-07 14:03 (run 16068295199), the only place the M1b screens exist. BUILD-PLAN 6.2 and 6.4, README, and
ADVERSARIAL-REVIEW-2 and REVIEW-M1A for the format. I did not build any of this milestone.

Method: I read the code behind every M1b route, tool and page. Three readers split the code (units and briefing; map;
radio, announcements, player pages) and I re-checked each Blocker and Major myself. Then I ran throw-away integration
tests against the real app and a real Postgres (Testcontainers, `nice -n 10`, one at a time). The tests are not in this
PR. **Proven** means the test failed the way the finding says. **By reading** means I did not run it, and I give the
lines. I ran no Vitest or Playwright (known local binding issue; not a finding).

## Verdict

**FAIL. Three blockers and ten majors. Do not release M1b to the beta faction as built.**

- The server work is careful. Route checks, the published-versus-draft rule, the SSRF guard, the CSP and the Tracking
  T1 server are sound (section 6).
- But a real person cannot use what was built. A plain player cannot open any player page (B1). Nobody can ever be a
  squad leader or platoon leader (B2). A leader cannot open a plan from My plans, and cannot find Radio, Announcements,
  Change requests or Print (B3).
- Every test and every screenshot signs in as the owner, so none of these showed up.
- The Tracking half is not done: the T1 server is not deployed, and the iOS, Android and submit issues are open (M10).

Counts: **3 Blockers, 10 Major, 16 Minor, 7 Nits.**

Tracking compat rules (the seven rules): the code I read in #41, #42, #50 and #52 follows them. The gaps are about
delivery, not about compat (M9, M10). See section 5.

---

## 1. Blockers

### B1. A plain player cannot open any player page (P05, P06, P08, B02, B03, MP3, CM1 link; #1024, #1030, #1037, #1038, #1035)

- **Problem:** Every plan page, including the player ones, sits inside `PlanWorkspace`. It always loads the overview
  (`web/src/components/PlanWorkspace.tsx:63-66`). The overview needs `SquadLeader`
  (`Api/Plans/OverviewService.cs:98`). A plain player gets 403, and the shell then shows only "The plan could not be
  loaded" (`PlanWorkspace.tsx:70-80`). `home`, `request-change`, `briefing/read`, `map/player` and `radio` are all
  children of that shell (`web/src/routes.tsx:96-140`).
- **Proven:** a rostered player calls `GET /api/plans/{id}/overview`: `403`. The repo's own test says the same, on
  purpose (`Plans/OverviewTests.cs:121-130`, "a plain player does not read the staff's overview").
- **Why the tests are green:** the Playwright specs for P05, P06, P08, B02, B03 and MP3 all sign in as BARON, the owner
  (`web/e2e/smoke.spec.ts:649-660`, `screens.spec.ts:959-973`). The shots show the staff shell with "Edit briefing",
  not the player's bottom bar (compare `B03-390.png` with `boards/b03`). No test loads a player page as a player.
- **Who it hurts:** every player on Raven (164 of them). The group text from CM1 links to `/plan/plans/{id}`
  (`web/src/pages/AnnouncementsPage.tsx:261`), which is the same dead page for them. The whole M1b player story
  (assignment, nets, briefing, map, give up a place, ask to change squad) cannot be reached by a player.
- **Fix:** Let the shell load for a player (give it a small player view, or skip the overview for `Player`). Add a
  Playwright test that signs in as a rostered non-staff account and opens P05, B02, MP3 and P08.

### B2. Nobody can ever be a squad leader or platoon leader (H01, H03, B01, CM1, G01; #1020, #1021, #1023, #1034)

- **Problem:** `EventPlayer.UnitRole` is the only thing that makes `PlanRole.SquadLeader` or `PlatoonLeader`
  (`Api/Auth/PlanAccess.cs:80-88`). Searching all production code, nothing sets it. The only assignment is
  `Api/Data/DevSeed.cs:133` (development seed). `HierarchyService.SetPlayerRoleAsync` writes only the free-text `Role`
  (`Units/HierarchyService.cs:95-101`). The import lists `"UnitRole"` as a field name and applies none of it
  (`Import/ImportCommitService.cs:53`). No request type, controller or MCP tool accepts a unit role.
- **What breaks because of it:**
  - The "Leaders" audience of a briefing section reaches staff only (`Briefing/ContentService.cs:132-147`).
  - H03 (view-only units for a unit leader) can never be shown to a real person.
  - CM1 "its leaders" matches nobody (`Announcements/AnnouncementService.cs:235`).
  - The send gives every player the Tracking role "Soldier" (`Send/TrackingSendPlan.cs:44-45`, `SendRosterRows.cs:37`),
    so no leader in Tracking can command.
  - The "SL" badge and "Leader KNOX" text read the free-text role (`web/src/pages/UnitsPage.tsx:368`,
    `UnitsViewOnly.tsx`), and no screen sets that either.
- **Why the tests are green:** they build leaders through the test factory, `NewPlayerAsync(..., UnitRole.SquadLeader)`
  (`Units/HierarchyTests.cs:53,80`, `Briefing/BriefingEditorTests.cs:209,276,339,398`). The test hands itself the one
  thing the product never makes.
- **Who it hurts:** BARON. He builds squads and names KNOX leader. KNOX gets no leader rights anywhere, and in Tracking
  he is a Soldier.
- **Fix:** Make "Squad leader" and "Platoon leader" real controls on H01 (and in `set_units`, `move_player` and the
  import), written to `UnitRole`, and send them as roles. Add a test that makes a leader only through the API, then
  checks `/overview`, the briefing audience and the send roles.

### B3. The built M1b pages cannot be reached from the app (H03, B02, B04, CM1, CM2, R05, P05, MP3, O01; #1024, #1025, #1032, #1034, #1038)

- **Problem (By reading):**
  - My plans draws "Open" as `disabled` with the hint "Opens in the next release"
    (`web/src/pages/MyPlansPage.tsx:107`). The card is not a link. A leader who signs in again cannot open a plan.
  - The plan sidebar draws Radio and Announcements greyed as "Coming soon" and not linked
    (`web/src/components/PlanWorkspace.tsx:54-57, 160-168`). The pages exist (`routes.tsx:110-112`).
  - There is no link to change requests. The overview shows only a number (`web/src/pages/OverviewPage.tsx:45`). The
    board shows a "Change requests 3" item.
  - Nothing links to `/home` (P05), `/map/player` (MP3), `/briefing/read` (B02) or `/briefing/print` (B04). The reader
    page leaves the Print button out (`pages/BriefingPage.tsx:27`). A search of `web/src/pages` and `components` finds
    only the routes.
- **Evidence:** the CI screenshots show Radio and Announcements dimmed while the Radio page is open (`CM2-1440.png`).
- **Who it hurts:** a returning leader, on day two. #1025 ("PDF at A4") cannot be met from the UI.
- **Fix:** Enable "Open" (or link the card). Replace `SOON` with real, role-filtered links: Radio, Announcements,
  Change requests with its badge, Print on B02. Link P05 for a player.

---

## 2. Major

### M1. The first send never sends the briefing, says why wrongly, and never sends the files (B01, G01; #1040, #1023, README step 5)

- **Problem:** `Send/SendJobExecutor.cs:175` hard-codes the first send's briefing part as skipped with the text
  "No sections are marked for Tracking yet." This is false when the leader turned "In the Event briefing" on in B01.
  Only a later "Send update" runs `BriefingUpdateAsync` (`:292-301`). That call passes `[]` for files, and nothing calls
  `UploadBriefingFileAsync` (`TrackingApiClient.cs:301`). B01 tells the leader "Raven reads it offline in Tracking, with
  the files" (`web/src/pages/BriefingEditorPage.tsx:416`). #1040 asks that the send "publishes the briefing version and
  shows its number".
- **Evidence:** `Send/HandoffContractTests.cs:366-371` asserts the skip ("the first send does not carry a briefing"), so
  the test locks the gap in.
- **Who it hurts:** BARON. He turns the toggle on, sends, and the phones have no briefing until he finds "Send update".
  The part's text tells him there is nothing to send.
- **Fix:** Run `BriefingUpdateAsync` in the first send. Upload the section files and name them in the PUT. Say the real
  reason when a part is skipped.

### M2. The print sheet shows the co-leaders-only annex, and it is meant for the whole side (B04; #1025, #1034)

- **Problem:** `Briefing/ContentService.cs:127-136`: for staff `CanSeePublished` returns every published section.
  `web/src/pages/BriefingPrintPage.tsx:98-104` prints each one with no audience mark. #1025 says the sheet is "the
  announcement attachment and the beta rollback". The `m1-screens/B04-1440.png` shot (signed in as Chris) prints a
  "Leaders annex" with no label.
- **Who it hurts:** BARON prints or saves the PDF and sends it to the side. The co-leaders-only section goes with it.
- **Fix:** Print the "everyone" view only, or label every section by audience and warn before print.

### M3. Players can read people who hold no place, through the units list (H01, P08, R05; #1020, #1038; REVIEW-M1A M4)

- **Problem:** `Units/HierarchyService.cs:262-291` (`GetRosterHierarchyAsync`) lets a `Player` read it and filters
  nothing by `Status`. It lists every roster row, including declined, waiting, wait-listed and unclaimed ones.
- **Proven:** a plain player's `GET /api/plans/{id}/units` returned "Declined Dee" (`Lapsed`) and "Waiting Wes"
  (`WaitingForApproval`) in `unassignedPlayers`.
- **Who it hurts:** a person the leader turned away is named to everyone. P02b says a waiting player "sees nothing of
  the plan", and everyone else sees them. `RequestChangePage` reads this route.
- **Fix:** Show only rows that hold a place (`OnTheSide`). Add a test with one row for each status.

### M4. A player who gives up a place can come back past the cap, and so can a person who was declined (P05; #1037)

- **Problem:** `Roster/PlayerHomeService.cs:125` sets the row to `Lapsed` and the comment says it is "never offered or
  claimed again". REVIEW-M1A B1 (proven) showed that `RecruitingService.JoinAsync` moves a `Lapsed` row back to
  `OnTheSide` before the cap check (`Recruiting/RecruitingService.cs:257-264`). So "give up my place" can be undone by
  the same person, and the freed place is not free. (By reading; B1 of M1a is still open, so this follows from it.)
- **Fix:** As in M1a B1. Give "gave up" its own state. Add a test: give up, then join again.

### M5. `move_player` emails a player and has no confirm step (#1022; BUILD-PLAN 3.3)

- **Problem:** `Mcp/UnitsMcpTools.cs:40-67`: a write token moves a player and the service enqueues the squad-change
  email (`Units/HierarchyService.cs:328-338`). The tool's comment says "NO CONFIRM STEP, LIKE THE WEB". #1022 asks for
  "preview-and-confirm when the action emails". A looping assistant can email the whole roster, one move at a time.
- **Fix:** Preview and confirm for a move that sends an email, or a batch preview for the whole call. The web drag
  should not send one email per move either (batch them, or send on "Done").

### M6. Two nets with one name on one channel are not shown as a conflict (CM2; #1032)

- **Problem:** `Radio/RadioPlanner.cs:116,121` folds nets by name before it looks for a shared channel, and
  `RadioService.cs:283-295` does not require unique names.
- **Proven:** two nets both named "Command" on FRS 1 were accepted (200, 200) and the reply had `conflicts: []`.
- **Who it hurts:** a leader who copies a net twice, or two platoons with one name, believes the plan is clean while two
  platoons share one channel.
- **Fix:** Group by net id, and refuse or warn on a repeated name.

### M7. Map files and links have no audience, and MP3 promises offline files that are never sent (MP1, MP3; #1027, #1030)

- **Problem:** Board MP1 shows per-file "leaders only", "Hide" and "in Tracking". The build has none of them. Every player
  can list and open every file and link (`Maps/MapResourceService.cs:69,165,171`, `web/src/pages/PlayerMapPage.tsx:34`).
  `PlayerMapPage.tsx:90` says "Files for Tracking also open offline there", but the send never reads `MapResources`
  (searched `Send/`).
- **Who it hurts:** a leader who pastes a private CalTopo link for staff, and a player who expects the file offline.
- **Fix:** Add the audience and the Tracking mark, or remove the sentence and say on MP1 that every player sees every
  file. Write the decision down.

### M8. A deleted plan or account leaves its map and trace files on disk, and the trace layer skips the quota (#1029, #1027; S04)

- **Problem:** `Plans/WithdrawService.cs:187` and `Accounts/AccountDeletionService.cs:94` remove rows only. Nothing
  removes `plans/{planId}/…`. The upload-slot rows cascade away too, so `OrphanUploadSweeper` never sees the files.
  The trace layer never calls `UploadSlotService` (`Maps/TraceLayerService.cs:103`); `Maps/TraceWorker.cs:242` writes
  up to 4,000 tiles per layer, so its 10 MB source, page image and tiles count against no limit. (By reading.)
- **Who it hurts:** a leader who deletes a plan or account and expects the data gone; the shared disk on wolf-prime.
- **Fix:** Delete the plan's folder in the same step as the rows. Count the trace files in the quota.

### M9. The shared map-editor package cannot be used by Planning, and Planning still keeps a changed copy (T9; #1045, #1046, #1028; BUILD-PLAN Q6, risk 5)

- **Problem:** The published package declares the peer range `"maplibre-gl": "^4.7.1"`
  (`airsoft-app/packages/map-editor/package.json:37`). Planning uses `maplibre-gl` `5.24.1` (`web/package.json:22`),
  chosen on purpose because 4.x has a critical XSS advisory (Planning commit `99071e7`; airsoft-app PR #39, open). So
  Planning cannot install the package as published. Planning still ships its own changed copy
  (`web/src/vendor/map-editor/`, "PLANNING CHANGE" lines at `Editor.tsx:474-475`), which is a second editor. #1045
  asks Planning to "swap its vendored copy for the package" and #1046 asks Planning to "install the pinned version in
  CI". Nothing in Planning refers to `@erichexter/map-editor` (searched). The package's own Editor still uses the 4.x
  `preserveDrawingBuffer` option (`packages/map-editor/src/Editor.tsx:441`).
- **Also:** Tracking web is still on 4.x with the advisory until PR #39 lands. That page holds the 14-day refresh token.
- **Fix:** Land #39, move the package to the 5.x range with the `canvasContextAttributes` change and the `transformRequest`
  hook, then replace `web/src/vendor/map-editor` with the pinned package, or accept the fork in writing.

### M10. The Tracking half of M1b is not delivered (T1 server not deployed; iOS, Android, submit open; #1040, #1041, #1042, #1043, #1044, #1045, #1046)

- **Problem:** #1040's own comment says the T1 server "is NOT deployed". #1040 is closed, but its criterion is "merged
  and deployed with Hex's OK". Its Tracking issue, `airsoft-app#14`, and #15 to #20 are all open. #1043 (web tab) is
  closed while `airsoft-app#17` is open. #1041, #1042 and #1044 have no PR at all. BUILD-PLAN 6.4 says "T1 server
  deployed and the 1.0.4 builds submitted at the start of this stage", and its acceptance test says "a 1.0.4 app reads
  the Event briefing in airplane mode". The beta entry needs 1.0.4 live in both stores (#1076).
- **Who it hurts:** the schedule, and the honesty of "closed". App review is the critical path (BUILD-PLAN risk 2).
- **Fix:** Deploy T1 (create `BRIEFING_FILES_DIR`, reinstall the service file). Build and submit the two apps now. Reopen
  #1040 and #1043 or close the Tracking issues with the merged PRs and say what is still undeployed.

---

## 3. Minor

- **m1. M1b screenshot evidence is not in the repo.** `m1-screens` holds only B04 and S04. The M1b shots exist only in
  the CI artifact of 14:03, which predates the later PRs. Final shots of H01 to H03, B01 to B03, MP1 to MP3, CM1, CM2,
  P05, P06, P08, R05 and C06 at 1440 and 390 are not committed next to the boards. #1024 and #1025 are still open, and
  the PRs say "Part of", not "Closes".
- **m2. The shots show the owner, not the player, on the player boards.** `B03-390.png`, `P05`, `MP3-390.png` use the
  staff shell and the top tab strip. The boards show a player with a bottom bar (Home, Briefing, Map, Roster).
- **m3. Board pieces are missing and not all written down.**
  - B01: "Preview as…", "History (4 versions)" and "Email the readers" are left out. The page comment says so
    (`BriefingEditorPage.tsx:28-31`). That is good. B01 also has no drag handle (Up and Down buttons instead).
  - CM2: no "Print card"; the change log has no "Export CSV" or filters.
  - CM1: no "Also pin it on Raven's page".
  - P05: no "Before the event" card, no player bottom bar.
  - H01: no Command element creator (`AddUnit` posts only a name), no "…" menu, no "ATLAS changed 2 squads" banner.
  - Rename and Delete buttons are `md:opacity-0` until hover (`UnitsPage.tsx`), so an iPad never shows them.
- **m4. The MP2 editor is Tracking's editor, not the board.** At 390 the map sits after about 2,400 px of panels
  (`m0-screens/MP2-390.png`). The copy is Tracking jargon ("Objectives & POIs", "Click the map to place ATTACK",
  "Contested/Secured/Lost", affiliation "Enemy" in `Maps/MapService.cs:357` and `Mcp/MapMcpTools.cs:31`). The board shows a
  "New point" popup with "Who sees it". Board MP2 says OPFOR, never "Enemy".
- **m5. The MP1 pack estimate is 40 tiles / 2.0 MB in the real shot, and the board says 30 / 1.5.** The unit test checks
  an unpadded box (`MapPackTests.cs:61-69`). Tracking's padding is probably right. Write the decision down.
- **m6. A bad boundary is stored and then breaks every later read.** `Maps/MapService.cs:450-452` accepts
  `[["a","b"],…]`. `MapPackService.cs:216` then throws on `GetDouble`, so the summary, the check and the scheduled
  send check answer 500. It is reachable through the API and `set_map`. A zero-area AO also counts as "drawn".
- **m7. The SSRF guard's wiring is untested.** `Maps/PublicOnlyConnect.cs` is sound (section 6), but the tests cover
  only `IsPublic` and use a fake fetcher, so deleting the `ConnectCallback` stays green. `MapPackService.cs:51` reads the
  whole body (use `ResponseHeadersRead` and a byte cap). 198.18/15, NAT64 and 6to4 are not blocked.
- **m8. `set_map` has no confirm step.** It can change a "leaders" point to "everyone", and it takes `attested=true` for
  the imagery licence, which the assistant answers for the person (`Mcp/MapMcpTools.cs:101-113`). `write_briefing_section`
  with `publish:true` can change an audience and publish with no confirm (`Mcp/BriefingMcpTools.cs:143-156`).
  Both are judgement calls under #1016 ("changes access"); write down the decision.
- **m9. Trace upload edge cases.** `IFormFile` binds before the access check, so any signed-in account can spool 10 MB
  (`Controllers/MapController.cs:74-79`; the comment above it is wrong). Only PDF page 1 is used. EXIF rotation is
  ignored (`Maps/TraceRenderer.cs:296`), so a phone photo shows sideways. PDFium runs in the API process. The stale
  test `TraceLayerTests.cs:253-290` says the send "is not built" and never runs `SendJobExecutor`.
- **m10. Briefing limits do not match Tracking's.** Planning allows 100,000 characters per section and any number of
  sections (`Briefing/ContentService.cs:30`). Tracking takes 50,000 and 100 (`airsoft-app Briefing.cs:77-78`). Nothing
  checks before the send, so the briefing part would fail after the game exists.
- **m11. Editor lock and squad cap.** The lock is renewed every 4 minutes while a tab is open
  (`BriefingEditorPage.tsx:~100`), so a forgotten tab blocks the other leader. The board says 10 idle minutes. The squad
  cap of 10 is client-only (`web/src/lib/units.ts:7`), the text "set in Faction settings" points to a setting that does
  not exist, and a bulk drop ignores the room left (squads reach 14/10).
- **m12. R05 decision email.** It sends the player's own request text as "Requested change" and never names the squad
  (`RosterChangeRequestService.cs:229,240`). The board promises squad leaders get a copy. A 429 on the email arrives
  after the approval is saved. A squad leader keeps the leader role after a move.
- **m13. Announcements.** "Also email 164 players" sends on one click with no confirm. There is no Reply-To and no way
  to stop mail (`Email/EmailService.cs:201`). The blast queue is in memory, so a restart after the commit leaves
  "Sending" forever and the blast counts against the daily cap (`AnnouncementService.cs:150-156`).
- **m14. Dead and half-built controls.** "Email last time's players" on E04 has no handler
  (`web/src/pages/RecruitingPage.tsx:87`). The map copy from an owned Tracking game, named in #1039, is not built.
  The CHIRP import into the real app, which #1032 asks for by hand, was not done (PR #1158 says so).
- **m15. `PublicBaseUrl` is used two ways.** The deploy value is `https://blufor.hexception.com/plan`
  (`deploy/wolf-prime/compose.yml:53`). Some code treats it as the root and adds `/plan`: the join link in the import
  email (`Import/ImportCommitService.cs:202`), the share card (`Program.cs:263-267`) and the planning link sent to
  Tracking (`Send/SendJobExecutor.cs:433`) give `/plan/plan/…`, and the reminder link `…/plan/airsoft/help/download-map`
  (`Send/SendScheduler.cs:135`) is not a real path. Other code treats it as the plan base (`Mcp/AnnouncementMcpTools.cs:97`,
  `Middleware.cs:145`). The tests set it to a root in some places and to `…/plan` in others
  (`Send/SendPlanningLinkTests.cs:21-26`, `Fixtures/PlanningApiFactory.cs:69`), so they never meet. By reading; this is
  M1a and M2 code, but it breaks the links M1b announcements and players use.
- **m16. The Tracking briefing test cannot fail on the real rule.** `airsoft-app/apps/web/src/pages/briefing.test.tsx:101`
  feeds a "player payload" and checks that the page shows it. It proves the page does not filter, not that the server
  does. The server rule has its own test (`BriefingTests.cs:66-100`), which is good.

## 4. Nits

- **n1.** `docs/ai-assistant.md:54-62` lists only `set_map` and `validate_map` under "Today". `set_units`, `move_player`,
  `write_briefing_section`, `set_radio_plan` and `draft_announcement` are all built and still listed as "Next (M1)".
- **n2.** The Planning Markdown renderer has no code spans or fences, but Tracking's does (`briefingMarkdown.tsx`).
  A leader sees plain backticks in Planning and code on the phone.
- **n3.** The MP1 dropzone says "up to 10 MB" and the board says 25 (`MapPage.tsx:22`; the server takes 25).
- **n4.** The H02 sheet puts the platoon select above the list; the board puts it below. The platoon count "27/30" can pass its cap
  because HQ people count.
- **n5.** The B04 footer prints a GUID URL, not the board's readable one. At 390 the comms table cuts off at "ALTERNA".
  The CM2 table and the plan tab strip also cut off at 390 and nothing says they scroll.
- **n6.** An iPhone HEIC upload gets an error that lists KML and ZIP.
- **n7.** Tracking T1: a new file with no audience becomes `all` (`Briefing.cs:269`, `NormalizeAudience(null)`). Planning sends
  no files today, so no harm yet, but "forgot the audience" should not mean "everyone". Unattached uploads are never
  cleaned (capped at 150 MB per game).

---

## 5. Acceptance by issue

"Met" means I found no gap in the review. "Gap" points to the finding.

| Issue | Board | Result |
|---|---|---|
| #1020 units builder | H01 | Gap: B2 (no way to make a leader), M3, m3, m11. Drag and tap moves work. |
| #1021 tap move, view-only | H02, H03 | Gap: B2 (H03 has no real audience), B3. Tap sheet is sound. |
| #1022 MCP `set_units`, `move_player` | n/a | Gap: M5 (no confirm on the email). Limits and audit met. |
| #1023 briefing editor | B01 | Partial: M1, m3, m11. Draft and publish, lock and 50 KB limits work. |
| #1024 player view | B02, B03 | Not met: B1, B3, m2. Issue is open. |
| #1025 print A4 | B04 | Not met: M2, B3, nit n5. Issue is open. |
| #1026 MCP `write_briefing_section` | n/a | Met, with m8. |
| #1027 map page | MP1 | Gap: M7, m5, n3. Satellite default and zoom 13 to 16 met. |
| #1028 map editor | MP2 | Gap: M9, m4, m6. Vendored, not the package. |
| #1029 PDF trace layer | MP2 | Gap: M8, m9. Planning only: met, the send does not read it. |
| #1030 player map | MP3 | Not met: B1, M7. Leaders-only points cut in SQL: met. |
| #1031 MCP `set_map`, `validate_map` | n/a | Met, with m8. Same rows as G01: met. |
| #1032 radio nets | CM2 | Gap: M6, m14 (CHIRP by hand), B3. Legal lists and CHIRP file are correct. |
| #1033 MCP `set_radio_plan` | n/a | Met. |
| #1034 announcements | CM1 | Gap: B2 (its leaders), B3, m13. Audiences and results are met. |
| #1035 copy for Facebook and text | CM1 | Gap: B1 (the link in the copy opens a dead page for players). |
| #1036 MCP `draft_announcement` | n/a | Met. Drafts nothing without write plus confirm. |
| #1037 player home | P05, P06 | Not met: B1, B3, M4. |
| #1038 change requests | R05, P08 | Not met for players: B1, B3. Staff board: m12. |
| #1039 copy from a past plan | C06 | Partial: m14. Access check on both plans: met. Players never copied: met. |
| #1040 T1 server | n/a | Code met (section 6). Not deployed: M10. Send gap: M1. |
| #1041 iOS 1.0.4 | G08, G11 | Not met: not started (M10). |
| #1042 Android 1.0.4 | n/a | Not met: not started (M10). |
| #1043 Tracking web tab | n/a | Code met. Issue closed, Tracking issue open, not deployed (M10). |
| #1044 submit 1.0.4 | n/a | Not met (M10). |
| #1045 map-editor package | n/a | Gap: M9. Package builds and passes its tests. |
| #1046 publish from CI | n/a | Gap: M9. Publish workflow is sound (section 6). Planning does not install it. |

Tracking compat rules, for #41, #42, #50, #52:

| Rule | Result |
|---|---|
| 1 Additive only | Met. New tables, routes, `/meta` feature `events.briefing`; one additive migration. |
| 2 Existing routes keep meaning | Met. #50 moves code behind an adapter that makes the same calls (`trackingStorage.ts`). |
| 3 Defaults reproduce today | Met, with n7 (a file with no audience defaults to `all`). |
| 4 Error shapes stay | Met. `{error, reason}` with 400, 404, 409. |
| 5 Old-client contract tests | Met for `/meta` (both lists updated, additive). The new routes have their own tests. Role sweep lists the three new GETs. |
| 6 New app, old server | Met for the web tab (hidden unless `/meta` lists the feature, `EventLayout.tsx:20`). Planning reads `/meta` too. The apps are not built. |
| 7 Server first, then apps behind a flag | Not yet: the server is not deployed and no app work exists (M10). |

## 6. What I checked and found sound

- **Route access.** Every M1b plan route reaches `IPlanAccess.RequireAsync`. `RouteRoleMatrixTests` reads the live
  routing table, seeds real sub-resources, and counts only 403 and 404 as a refusal. Stranger and player are refused
  on every route off its short list, with controls for owner and co-leader. M3 and B1 are about what a role may do on a
  route, not a missing check.
- **Draft against published.** A player gets only the published snapshot (title, body, audience as last published); the
  draft never reaches them (`Briefing/BriefingModels.cs`, `ContentService.cs`). The send filters
  `PublishedAudience != CoLeaders` and sends published text (`SendJobExecutor.cs:296-298`, `SentState.cs:88`).
  Attachment download goes through the same visibility check and answers 404.
- **Files in.** 25 MB per file and 150 MB per briefing are enforced. The type list leaves out HTML and SVG. Raw HTML in
  Markdown is stripped in a loop until stable, and the renderers build React elements only. `safeHref` blocks
  `javascript:` and `data:`. The CSP smoke test for an injected inline script exists.
- **SSRF.** `Maps/PublicOnlyConnect.cs` resolves once, refuses private, loopback, link-local and CGNAT addresses, and
  connects to the address it checked, so DNS rebinding does not work. Redirects are off (`Program.cs:152-153`). Only
  the tile test and pack size fetch a user URL.
- **CSP.** `Infrastructure/Middleware.cs:21-26`: the only change is `https://tiles.hexception.com` for images and
  connect. MapLibre's worker is served from `'self'`. No inline script.
- **Map privacy.** "Leaders" points and zones are cut in SQL for the player view (`Maps/PlayerMapService.cs:57-64`) and
  never sent (`SendJobExecutor.cs:572-573`). The trace layer is staff only, tiles included, and never read by the send.
  `set_map` runs in one transaction. Trace upload reads the file's first bytes, has a pixel cap before decode, a time
  limit and a one-slot gate.
- **MCP.** `write_briefing_section`, `set_units`, `set_map` and `set_radio_plan` need `RequireWrite`. `draft_announcement`
  sends only with write plus a bound, single-use confirm token, and a draft sends and stores nothing. `validate_map` checks the
  token scope by hand and gives a read token the last tile test only.
- **Radio.** FRS, GMRS, MURS and PMR446 frequencies are correct. The CHIRP header is right. The CSV cleaning blocks
  spreadsheet formulas. The marshal net is reserved. Same-region conflicts work apart from M6.
- **Announcements and email.** Email text is HTML-encoded. `HeaderSafe` strips control characters from the subject.
- **Copy from a past plan.** It needs staff on both plans, copies drafts only, and never copies players.
- **Copy.** `node tools/copy-check.mjs`: 0 hits. The opposing side is OPFOR in the web copy and in the MCP default
  (`Mcp/PlanningMcpTools.cs:107`), apart from the affiliation word "Enemy" (m4).
- **Tracking T1 server (#41).** Reads are member-level and the audience is cut on the server for the list and for file
  ids; a leaders-only file answers 404 to a player. Writes are in `NeedsAdmin`. Files are stored under
  `BRIEFING_FILES_DIR`, never under `wwwroot`, and are served as attachment with `nosniff` and `sandbox`. The ETag is the
  SHA-256. Racing publishes cannot share a number (unique index, 409). The migration is additive.
- **Tracking web (#42, #50, #52).** No raw HTML; links only for http, https and mailto. The Briefing tab is hidden
  without the `/meta` feature. #50 changes one existing test only to widen its file glob. The publish workflow runs on the
  repo's own runner, publishes only from `master`, uses the job token with the smallest scope, and decides "publish" only
  on a real 404 from the registry.

## 7. What must happen before release

1. Fix B1, B2 and B3, with a Playwright test that signs in as a rostered player and a unit leader made through the API
   only. Add the screens to the repo.
2. Fix M1 to M10, or have Hex accept each in writing in #1047. M7, M8 and M9 could move to a named M2 issue.
3. Deploy T1 and start the two app builds now (M10). App review is the critical path.
4. Fix M1a B1 and B2 first. M4 and several M1b screens depend on them.
5. Re-run this review on B1 to B3, M1, M3, M4 and M6 with the same throw-away tests.

---

## 8. Re-check after the fixes (2026-12-08, #1047)

Checked on `master` at `37d0d19`, then merged with `abae843`. A different session from the builders and from the
first reviewer did this check.

### 8.1 Every Blocker and Major, and its fix

| Finding | Issue | Fix PR | Status |
|---|---|---|---|
| B1 player cannot open the shell | #1245 | #1254 | Fixed. A player gets a small shell view and the player sidebar. |
| B2 nobody can be a leader | #1247 | #1256, and commits `f725158`, `9f04a29` | Fixed. Staff set "Squad leader" or "Platoon leader" on H01. MCP role changes need a confirm. |
| B3 pages cannot be reached | #1246 | #1255 | Fixed. "Open" works. Radio, Announcements, Change requests and Print are links. |
| M1 first send skips the briefing | #1249 | #1260 | Fixed. The first send puts the briefing and its files. |
| M2 print shows the co-leaders annex | #1248 | #1258 | Fixed. The print sheet has only "everyone" sections. |
| M3 players read people with no place | #1248 | #1258 | Fixed. The units list has only rows that hold a place. |
| M4 give up, then join past the cap | #1250 | #1265 | Fixed. A lapsed row joins through the cap and the waitlist. |
| M5 `move_player` emails with no confirm | #1251 | #1261 | Fixed. A move that emails needs a confirm token. |
| M6 two nets with one name hide a conflict | #1251 | #1261 | Fixed. Conflicts group by net id. |
| M7 map files have no audience | #1248 | #1258, #1325 | Fixed. A file or link can be leaders only. MP3 no longer promises offline files. |
| M8 files stay on disk; trace skips the quota | #1252 | #1262 | Fixed. The plan folder goes with the plan. Trace files count in the quota. |
| M9 Planning cannot use the map-editor package | #1253 | #1263 (part) | **Open.** `DECISION-M9-map-editor-fork.md` proposes to keep the fork. Hex must accept it on #1253. The package fix is in airsoft-app. |
| M10 Tracking half not delivered | #1041, #1042, #1044, #1045, #1046 | none | **Open.** Tracking work: app builds, submit, and the shared package. Not Planning code. |

### 8.2 The fixes bite (section 7, step 5)

Method: I broke each fix on purpose in one working tree and ran the regression test of each fix. Then I restored the
code. I did not commit the broken code. The backend tests ran against a real Postgres (Testcontainers, `nice -n 10`).

| Finding | Code broken on purpose | Test that went red |
|---|---|---|
| B1 | `OverviewService.GetPlayerShellAsync`: require `SquadLeader`, not `Player` | `OverviewTests.A_plain_player_loads_the_shell_view_without_the_staffs_data` (403) |
| B2 | `HierarchyService.ApplyUnitRoleAsync`: always write `UnitRole.Player` | `UnitRoleTests.A_squad_leader_made_through_the_API_gets_a_leaders_rights` (403) |
| B3 | `PlanWorkspace.tsx`: take Radio out of the staff sidebar | `ReachM1bPages.test.tsx` "the sidebar links Radio, Announcements and Change requests" |
| M1 | `SendJobExecutor.BriefingAsync`: skip the first send (the old bug) | `HandoffContractTests.The_first_send_carries_the_marked_briefing_and_its_files_and_names_the_version` |
| M2 | `BriefingPrintPage.tsx`: print every published section | `BriefingPrintPage.test.tsx` "leaves leaders-only sections off the sheet" |
| M3 | `HierarchyService`: no `OnTheSide` filter on the units list | `HierarchyTests.The_units_list_names_only_people_who_hold_a_place` |
| M4 | `RecruitingService.JoinAsync`: a lapsed row skips the cap | `PlayerHomeTests.A_person_who_gave_up_a_place_cannot_take_it_back_past_the_cap` |
| M5 | `UnitsMcpTools.MovePlayer`: no confirm for a move that emails | `McpUnitsTests.A_move_that_emails_needs_a_confirm_and_a_move_that_does_not_goes_straight_through` |
| M6 | `RadioPlanner.Conflicts`: fold nets by name (the old bug) | `RadioPlannerTests.Two_nets_with_one_name_on_one_channel_are_a_conflict_and_both_are_marked` |
| M7 | `MapResourceService.ListAsync`: show leaders-only files to everyone | `MapResourceTests.A_plain_player_never_sees_a_leaders_only_file_or_link` |
| M8 | `WithdrawService`: do not delete the plan's files | `PlanDeletionFilesTests.Deleting_a_plan_removes_its_files_and_leaves_other_plans_alone` |

Backend, with the nine breaks: 9 failed and 1 passed. The control that passed is
`PlayerHomeTests.A_person_who_gave_up_a_place_may_join_again_when_a_place_is_free`. No break touches it. On clean
`master`: 10 passed. Web, with the two breaks: 2 failed and 13 passed. On clean `master`: 15 passed.

### 8.3 Milestone issues

| Issues | State |
|---|---|
| #1020 to #1040, #1043 (Planning work and the T1 server) | Closed. |
| #1041 iOS 1.0.4, #1042 Android 1.0.4, #1044 submit | Open. Tracking app work (M10). |
| #1045, #1046 map-editor package | Open. Tracking work, tied to M9. |
| Fix issues #1245 to #1252 | Closed. |
| Fix issue #1253 (M9) | Open. Waits for Hex. |

### 8.4 Tracking compat

The Planning fixes change nothing in `airsoft-app`. Rule 7 (server first, then apps behind a flag) is still not met,
because the apps are not built (M10). Section 5 is still true for #41, #42, #50 and #52.

### 8.5 Minors and nits

The 16 Minors and 7 Nits do not block the release. BUILD-PLAN §6.2 asks only for Blockers and Majors. This re-check
fixed one Minor, m2 (section 8.6), and found one new Minor (section 8.7).

### 8.6 Screenshots of every M1b board, and the player boards as a player

The shots are in `design/2026-12/m1b-screens/`. I took them with the harness (`pnpm shots`) against a local stack of
this branch. All 17 boards have a 1440 and a 390 shot. P05 also has 360 and 320. MP2 also has its offline state.
B04 also has the A4 PDF. This also fixes m1: the M1b shots were only in a CI artifact.

**m2 fixed.** The player boards were shot as BARON, the owner. Now P05, P06, P08, B02, B03 and MP3 are shot as SHADE,
a plain player:

- `fixtures/raven.json` has a fourth account, SHADE (Ed Cole, 1-1 Viper). The dev seed binds his roster row to it.
  He has no staff role and no unit role. `DevSeedTests` checks that.
- Each player shot also checks the sidebar: "My place" is there, and "Recruiting" and "Roster" are not. So each
  player shot is a Playwright check of B1, as section 7 step 1 asks.
- Proof that the check bites: I shot P05 as VIPER, a squad leader, who gets the staff sidebar. The test failed.

I held each shot next to its board. The layout and copy match, except for these:

| Board | Difference | Status |
|---|---|---|
| P05, P08, B03, MP3 (390) | Top tabs, not the bottom tab bar on the board. | Known: m3. |
| P05 | No "Before the event" checklist. "Your radio nets" lists every Raven net, not only the squad and platoon nets. | Known: m3. |
| MP3 | No grid on the map. | Known: m3. |
| H01 | 10 platoons and a platoon picker, on purpose (#1081). | Known. |
| H01 (1440) | The new unit-role select (B2 fix) squeezes each row. Names show as "Al D..." or one letter. | **New. Minor.** |
| B01, CM1, CM2, R05 | As in section 3 (m3, m12, m13, m14). | Known. |

No difference is a Blocker or a Major. No player shot shows leaders-only data.

### 8.7 New Minor

- **m17. H01 rows are too narrow for a name.** The unit-role select (#1256) sits in each row of a squad card. At 1440
  the card is one third of the page, so the name shows as one letter or three. Fix: put the select in the row menu,
  or show it only on hover or focus.

### 8.8 Verdict of the re-check

**Not yet PASS.** B1 to B3 and M1 to M8 are fixed, and their tests bite. Two Majors are open: M9 needs Hex to accept
the fork on #1253, and M10 is Tracking app work. When Hex accepts M9 and M10 in writing on #1047, or the Tracking
work lands, M1b can pass.
