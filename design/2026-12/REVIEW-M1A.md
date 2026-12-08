# M1a "Start, confirm and recruit": independent adversarial review (release gate, #1019)

Reviewed: `master` at `404570b` (PR #1215). Milestone issues #990 to #1018 and #1133, and the merged PRs that closed
them. All M1a boards in `boards/`, the builders' screenshots (`m0-screens`, `m1-screens`, and the `board-screenshots`
CI artifact of 2026-12-07 14:03). BUILD-PLAN §6.2 and §6.4, README, and ADVERSARIAL-REVIEW-2 for the format.
I did not build any of this milestone.

Method: read the code behind every M1a route, then ran four throw-away integration tests against the real app and
a real Postgres (Testcontainers, `nice -n 10`). The tests are not in this PR. Where a finding says **Proven**, the
test failed the way the finding says. Where it says **By reading**, I did not run it.

## Verdict

**FAIL. Two blockers and eleven majors. Do not release M1a to the beta faction as built.**

- The build is careful in many places. Email confirmation, token handling, the route/role matrix, the copy check and
  the MCP confirm step are solid (section 6).
- But the recruiting rules do not hold. A leader's "turn away" can be undone by the person turned away, and the cap
  goes with it (B1).
- And the co-leader invitation, a whole board (A05), cannot be reached: no email is ever sent, and the screen says
  it was (B2).
- Several screens leak leaders-only data to players and unit leaders, and several "we email you" promises have no
  email behind them.

Counts: **2 Blockers, 11 Major, 12 Minor, 6 Nits.**

Tracking compat rules (the seven rules in API-COMPAT-PLAN.md): M1a changes nothing in `airsoft-app`, so they do not
apply to this gate.

---

## 1. Blockers

### B1. A person the leader turned away joins again by tapping the link, past the approval and the cap (E04, P01, P03, P03b; #1003, #1006)

- **Problem:** `DeclineAsync` sets the row to `Lapsed` (`Recruiting/RecruitingService.cs:342`). An offer that runs out
  and a person who leaves the waitlist also become `Lapsed` (`:374`, `:447`). Then `JoinAsync` finds that row by email
  and does this (`:257-264`):
  `if (existing.Status == RosterStatus.Lapsed) existing.Status = RosterStatus.OnTheSide;`
  It runs before the cap check and before the approval switch. No test covers decline-then-join: `RecruitingTests`
  has no such case (`Recruiting/RecruitingTests.cs`, the list of tests).
- **Proven:** cap 1, waitlist off, approval on. Sam joins, waits, the owner declines him (`Lapsed`). Ann joins, the
  owner approves her (side full). Sam posts to the same join link again: `200 OK`, `status 0`, row is `OnTheSide`.
  The side now has 2 on a cap of 1.
- **Who it hurts:** BARON. The "Decline" button does nothing against someone who presses Join again. A full side is not
  full. A player whose offer expired jumps the waitlist. In a shared Discord that is a Red Cell player.
- **Fix:** In `JoinAsync` do not move a `Lapsed` row back by itself. Send it through the same rules as a new join
  (full: waitlist or refuse; approval on: `WaitingForApproval`). Keep a separate state for "declined by the leader" so
  it stays declined. Add the test above.

### B2. No co-leader invitation email is ever sent, and the screen says it was (A05, S03, C02; #1010, #994, #1017)

- **Problem:** `StaffService.InviteAsync` (`Staff/StaffService.cs:63-124`) makes the invite row and returns the token in
  the HTTP reply. It queues nothing. `NotificationQueue.cs:6-69` has no co-leader invite job, and no other code sends
  one (searched `Email/`, `Notifications/`, `Staff/`).
  - The web page ignores the `token` in the reply and shows `Invitation sent to …` / `A new link is on its way to …`
    (`web/src/pages/FactionSettingsPage.tsx:53-57`).
  - `PlanCreation.CreateAsync` throws the token away (`Plans/PlanCreation.cs:46`). So the C02 field "Add co-leaders"
    and the MCP tool `create_faction_plan` ("sends N co-leader invitations", `Mcp/PlanningMcpTools.cs:146`) send nothing.
  - The tokens are stored only as a hash, so nobody can recover one later.
  - The accept page `/staff-invite/:token` exists (`web/src/routes.tsx:82`) and nobody can ever receive its link.
- **Why the tests are green:** `CoLeaderInviteTests.InviteAsync` reads the token from the API reply
  (`Staff/CoLeaderInviteTests.cs:29-35`), which a real invitee never sees. The test hands itself the one thing the
  product fails to deliver.
- **Who it hurts:** BARON, on day one. He adds ATLAS, sees "Invitation sent", and ATLAS never hears of it. The
  takeover after 72 hours (#1011, S03) can never be used, because there is never a second leader.
- **Fix:** Add an invite job and email: side, who invited, expiry, the `/plan/staff-invite/{token}` link. Return no
  token in the reply. Change the tests to read the token from the sent email (`FakeEmail`). Make the web copy say what
  really happened if the send fails. Also add the confirm-step test for the MCP path, which today protects nothing.

---

## 2. Major

### M1. A plan with no short name imports both sides of a ticket export, with no warning (C03, R04; #996, #1000, #1001)

- **Problem:** `SideFilter = allSides ? null : plan.ShortName` (`Import/ImportService.cs:73`). The short name is
  optional on C02 (`web/src/pages/PlanStepSidePage.tsx:75`, `Plans/FactionPlanService.cs:392`). With none, the library
  never filters (`MilsimPlanning.Import/ImportEngine.cs:214`, `wantsFilter` is false) and prints no warning (the
  warning at `:233` needs `wantsFilter`). The side name is passed as a synonym only, so it is not used as the filter.
- **Proven:** a plan with no short name, a 3-row CSV with `Team` = "Task Force Raven" (1 row) and "Task Force Viper"
  (2 rows): the preview lists 3 players and no warning.
- **Who it hurts:** BARON. The acceptance test says 300 rows become 164 BLUFOR rows. His 300 rows become 300, and
  Raven's roster holds all of OPFOR's attendees (names, emails). With "Email the players" ticked they get Raven's link.
- **Fix:** `SideFilter = plan.ShortName ?? plan.SideName`. Add a test with no short name. The shared test plan
  (`PlanScenario.NewPlanAsync`) has no short name, which is probably why the filter tests never saw this.

### M2. Any account that joined can close every open place with one loop (C03b; #1002)

- **Problem:** `ClaimByNameAsync` (`Import/ClaimService.cs:117-125`): if the caller is already on the plan, it sets
  `ClaimRevokedAt` on the place they asked for and answers OK. The list of places is public (`:77`, `GET /api/join/{slug}/places`),
  so every place id is known. Nothing ties the place to the caller. There is no way back: `ReopenPlaceAsync` only
  handles a place claimed by name and waiting (`Recruiting/RecruitingService.cs:539`).
- **Proven:** an owner pastes 3 names. Another confirmed account joins by the link, then claims each place by name.
  All three calls return OK. The open places go from 3 to 0.
- **Who it hurts:** BARON and his 17 players with no email. Their places are dead for good, and one prankster does it.
- **Fix:** If the caller is already on the plan, refuse and change nothing. Never revoke a place for a request that is
  not the person the place was made for. Add "reopen" for a revoked place.

### M3. Personal claim links are made and then thrown away; the page tells the leader to send them (C03b, C04; #1002, #1008)

- **Problem:** `ImportCommitService` returns each claim token once (`Import/ImportCommitService.cs:112, 170`). The web
  type has `links` (`web/src/lib/importApi.ts:87`) and nothing reads it (searched `web/src`). `PlacesToClaimPage`
  says "Message them their claim link" (`pages/PlacesToClaimPage.tsx:117`) and "a player who opens their own
  claim link (you message it to them) is in at once" (`:81-82`). C04 says "Send claim links to the 17 places".
  The route `POST /api/claims/{token}` (`Controllers/ClaimController.cs:21`) has no web page.
- **Who it hurts:** BARON has 17 names and no way to get 17 links. Only the claim-by-name path works, and it waits
  for approval and has the hole in M2.
- **Fix:** Show the links at import (copy all, copy one, download). Give a leader a way to make a new link per place
  (the old token is hash only). Add the web page for `/claim/:token`. Or remove the claim-link copy until it exists.

### M4. A player reads people the leader declined or has not accepted, and every account id (R01, E04, P02b; #1007, #1003)

- **Problem:** `RosterListService.ListAsync` lets a `Player` in (`Roster/RosterListService.cs:27`) and lists every row with an
  email, whatever its status. The row carries `Status` and the account id (`:99`, `:178`, no `[JsonIgnore]`). The counts
  `waitingApproval`, `waitlisted`, `joinedByLink`, `emailNotConfirmed` go to players too (`:38-45`).
- **Proven:** a player's roster reply contained "Declined Dee" (`Lapsed`), "Waiting Wes", "Wait Listed", the field
  `accountIdForRole`, and `waitingApproval: 1, waitlisted: 1`.
- **Who it hurts:** Players see who the leader turned away. P02b promises a waiting player "sees nothing of the plan",
  and everyone else sees them. Account ids are the Tracking user ids, handed to every player.
- **Fix:** For a non-staff role return only rows that hold a place (`OnTheSide`), no status, no account id, no waiting
  counts. Add a test that asserts absence for each status.

### M5. Unit leaders read every address on the side, and invitee addresses in the activity feed (S03, R01, E01; #1007, #1010, #1009)

- **Problem:** S03 says unit leaders see "own unit, email only" (`web/src/pages/FactionSettingsPage.tsx:199`, same as the board).
  `MaySeeEmails` returns true for any `SquadLeader` and above (`Roster/RosterListService.cs:22`), for all rows, and
  lets them search by email (`:55-66`). The test says "a squad leader emails their own squad"
  (`Roster/RosterListTests.cs:72-80`) and asserts only that `showsEmails` is true, not that the rows are their unit.
  Separately, the overview opens to a `SquadLeader` (`Plans/OverviewService.cs:98`) and its activity feed prints the
  address of every person invited to co-lead ("asked jo@… to co-lead", `Plans/ActivityText.cs:41`).
- **Proven:** a squad leader's roster reply contained another person's address.
- **Who it hurts:** 164 addresses to every squad leader the leader names. The board promised a smaller set.
- **Fix:** Filter rows to the unit for a unit leader. Put no address in the activity text. Test with two squads.

### M6. "On the side" is a different number on the roster than on the overview and recruiting (R01, E01, E04; #1008, #1007)

- **Problem:** The roster counts every row with an email, any status: `All = all.CountAsync` (`Roster/RosterListService.cs:38`).
  The header prints "{all} on the side" (`web/src/pages/RosterPage.tsx:120`). Overview and recruiting count only
  `OnTheSide` and `Offered`. #1008 is titled "a side that is the same size on every screen".
  `SideSizeAgreesTests` only tests unclaimed places (`Recruiting/SideSizeAgreesTests.cs`).
- **Proven:** 1 held, 1 declined, 1 waiting, 1 waitlisted: roster `all` = 6 (with the two test players), recruiting
  `onTheSide` = 3.
- **Who it hurts:** BARON sees "230 on the side" on the roster and "200 of 200" on the overview. This is the trust
  failure the issue was meant to prevent.
- **Fix:** One definition (`PlacesTakenAsync`) for every "on the side" number. Add a test with waiting, waitlisted and
  declined rows.

### M7. The join link is guessable, and anyone with it can read the unclaimed names (P01, C03b; review 2 M4 is still open)

- **Problem:** The slug is built from public words: side + event, for example `raven-kestrel-ridge`
  (`Recruiting/JoinSlug.cs:23-40`, `Recruiting/RecruitingService.cs:89`). The page `GET /api/join/{slug}` and the list
  `GET /api/join/{slug}/places` are anonymous (`Controllers/RecruitingController.cs:69-75`) and rate limited only by the
  300 per minute per IP global limit (`Infrastructure/RateLimits.cs:45`). The places list is the names of Raven's pasted
  players who have not claimed.
- **Who it hurts:** The opposing leader knows the event and Raven's name. He can read Raven's names and join Raven.
  Approval is on by default, but the names are out.
- **Fix:** Add a random suffix to the slug (4 to 6 characters). Make the open-places list need a signed-in, confirmed
  account, or show it only after the person gives their own name. Decide the review 2 M4 question with Hex.

### M8. S03 has no way to remove a co-leader, change a role or hand the side over (S03; #1010)

- **Problem:** The board draws a "…" menu per leader: "Change role · Remove · Transfer ownership". The page has a table
  and an invite box and nothing else (`web/src/pages/FactionSettingsPage.tsx:98-170`). `DELETE /staff/{id}` and
  `POST /staff/{id}/ownership` exist (`Controllers/StaffController.cs:30-63`) and nothing in `web/src` calls them. The board
  also shows a unit leader row and the tab row General / Staff / Visibility / Danger zone; the screenshot has neither.
- **Who it hurts:** BARON. A co-leader who has left cannot be removed, and the only way to change the owner is to wait
  72 hours for a takeover.
- **Fix:** Build the menu. Or cut the matrix cells that promise it and move the work to M1b.

### M9. Four screens say "we email you", and no such email exists (P02b, P03, P03b, P04; #1005, #1006)

- **Problem:** `JoinStates.tsx` promises "We email you if a place opens" (`:102-103, :233`), "leader approves; we email you"
  (`:196`) and "You get a squad and an email" (`:71`). The only email jobs are blast, squad change, change decision,
  takeover, import invite, send on hold and send reminder (`Notifications/NotificationQueue.cs`). Approving
  (`Recruiting/RecruitingService.cs:299-328`), an offer (`:357-412`) and declining (`:331-344`) send nothing.
- **Who it hurts:** A player on the waitlist gets a place offered for 48 hours and never knows. The offer lapses and
  moves to the next person. A player waiting for approval is never told the answer.
- **Fix:** Send an email on approve, on offer and on decline. Or take the promise out of the copy until the email exists.

### M10. The link close date does not follow the event, and a moved event closes the link early (E04, C01; #1003)

- **Problem:** `OpenLinkAsync` sets `JoinLinkClosesAt ??= DefaultCloseFor(plan)` once (`Recruiting/RecruitingService.cs:96`).
  Editing the event dates (`Plans/FactionPlanService.cs:203-221`) never touches it. A link opened before the dates were
  typed never closes. The doc comment says "so this moves when the event does" (`:574-576`); it does not. The comment also
  says "the night before"; the code is two days before (`:589`).
- **Who it hurts:** A leader moves the event a week later for weather. The link closes on the old date, every held
  offer lapses at that time (`SettleOffersAsync`, `:365-376`), and nothing tells him.
- **Fix:** Recompute the close time when the dates change (unless he set it by hand), and tell him on the page.

### M11. An unconfirmed account can send up to 500 emails per import from our domain (C03, R04; #1000)

- **Problem:** `ImportCommitService.CommitAsync` asks only for `CoLeader` (`Import/ImportCommitService.cs:62`). Staff access
  does not need a confirmed email (`Auth/PlanAccess.cs:55-62`). Tracking does not confirm email at sign-up. The mail body
  carries the side name and event name the sender typed (`Notifications/NotificationWorker.cs:158-170`). The cap is 500
  per commit (`:38`) with no daily cap and no per-account cap.
- **Who it hurts:** Our sending domain and Resend reputation. Anyone with a throw-away account can make a plan, paste
  500 addresses and send "You are on the list for <any text>" from us, then do it again.
- **Fix:** Require a confirmed email (`ConfirmedEmailGate`) to send any mail-out. Add a daily cap per account.

---

## 3. Minor

- **m1. Master CI is red.** Run 47882900114 on `404570b`: `HandoffContractTests.Row08` and `Row16` get 409 instead of
  202 (send update). Not an M1a screen, but no milestone is releasable on a red master. Every M1a issue lists "CI green".
- **m2. Screenshot evidence is thin.** X02 has no screenshot at all (#1013 asks for 1440 and 390). `E01`, `E02`, `E03`,
  `C06`, `S02` are not in `design/2026-12/*-screens`; they only exist in a CI artifact. The E01 shot shows left-over test
  data ("co.lead1440.73848@example.com") in Recent activity, and a "Send to Tracking" item that is enabled next to the
  text "opens in a later update". Commit the final set next to the boards.
- **m3. Open acceptance items.** The in-app browsers and the Facebook Sharing Debugger (#1004, #1005) are tracked in #1146,
  and the board's required "Emergency contact" in #1156. Both are open with no milestone. Hex must accept both before
  release. The join page deliberately omits the field (`JoinPage.test.tsx:256`), which is a sound call.
- **m4. Boards and screens differ.** C04: no QR, no preview card, no Messenger/WhatsApp/Discord, no "Email the N players" next
  step. E04: no preview card, no "Opened N times", no "Questions on Raven's form". P02a: no "Open until" chip, no sign-in link.
  S03: see M8. Each omission may be right, but none is written down.
- **m5. The join button has 3.98:1 contrast.** `JoinForm.tsx:129` uses dark `text-ink` on `#2F6BEB` (measured 3.98:1 from the
  P02A-390 pixels). The `Button` component uses white. This is the first button a player sees from Facebook, and it is
  hand-styled outside DS2.
- **m6. The old CSV importer still answers.** `POST /roster/validate` and `/roster/commit` (`Controllers/RosterController.cs:43-58`) have
  no side filter and no callsign rule, and a blank callsign overwrites a real one (`Roster/RosterService.cs:66`). The
  comment on `ImportController` says it goes when the UI moves. Remove it.
- **m7. Duplicate callsign on join is not marked.** #1005 says it "follows the one rule". `JoinAsync` keeps the callsign
  and neither marks the row nor asks for another (`Recruiting/RecruitingService.cs:285`). R01 has no duplicate marker.
- **m8. The commit trusts the preview it is sent.** The web sends the whole preview back (`Controllers/ImportController.cs:78-80`).
  Staff only, so this is not a hole. But a row with a 1,000-character name or `not-an-email` goes straight in
  (`Import/ImportCommitService.cs:81-84`). Validate length and shape again. Warn when an import goes over the cap.
- **m9. Drafts outlive the person.** `useDraft` keeps wizard text, including typed co-leader and OPFOR-leader addresses (third
  parties), in `localStorage` under a key with no account in it (`hooks/useUnsavedChanges.ts:4-26`). `clearSession`
  does not clear it (`lib/session.ts:115`). The next person on a shared computer sees it.
- **m10. The copy check has gaps.** It reads `.tsx` only and strips every `attr="…"` and `attr={…}` first
  (`tools/copy-check.mjs:63-69, 76`), so `placeholder`, `aria-label`, `title`, `alt`, the `.ts` files in `web/src/lib`, the C# error text
  and the email text are not checked. It passes today (0 hits; I also grepped those places and found none).
- **m11. "Email not confirmed" means something else.** The roster tab and chip with that name count rows with no bound
  account (`Roster/RosterListService.cs:39`, `web/src/pages/RosterPage.tsx:121`). A leader will read it as a thing he must fix.
- **m12. Opening the join page writes to the database.** `JoinPageAsync` increments a counter on every anonymous GET
  (`Recruiting/RecruitingService.cs:148`). Scrapers and guessers inflate it. The count is not shown on the E04 screenshot.

## 4. Nits

- **n1.** The takeover email shows UTC and says "Open Faction settings" with no link (`Notifications/NotificationWorker.cs:117-119`).
- **n2.** `card.png` sets no cache header, but the comment says an hour (`Program.cs:283`). The image holds no text (a documented choice).
- **n3.** The share link on the places page uses `window.location.host` (`web/src/pages/PlacesToClaimPage.tsx:44`), not the configured
  public URL that the import email uses (`ImportCommitService.PublicBase`).
- **n4.** `JoinPage.tsx:153` puts `ticketUrl` in an `href` without `safeHref`. The server only accepts http and https
  (`Plans/FactionPlanService.cs:357`), so this is depth only.
- **n5.** `PlanDto` still returns `opforSize` and `cap` to any player (`Plans/FactionPlanService.cs:442`). `opforLeaderEmail` is correctly staff only.
- **n6.** The 390 tab strip on the faction pages cuts "Map" and the rest off the edge (R06-390). It scrolls, but nothing says so.

---

## 5. Acceptance by issue

"Met" means I found no gap in the review. "Gap" points to the finding.

| Issue | Board | Result |
|---|---|---|
| #990 email code gate | P02b | Met. Limits, hashed codes, per-address caps and `ClaimPathGuard` both ways are sound. |
| #991 landing | M01, M02 | Met. Not reviewed in depth. Copy check clean. |
| #992, #1133 My plans, first run | O01-O03 | Met. |
| #993 step 1 | C01, C05 | Met. |
| #994 step 2, OPFOR as a name | C02 | Gap: co-leader emails (B2). |
| #995 import library | n/a | Met. Payment columns are locked and dropped. |
| #996 ticket exports | C03, R04 | Gap: M1. |
| #997 Facebook paste | C03c | Met. A paste is never side filtered, so M1 does not apply. |
| #998, #999 forms, Discord | C03 | Met. |
| #1000 API preview and commit | C03 | Gap: M1, M11, m8. |
| #1001 import UI | C03, R03, R04 | Met. "Email now" is unticked by default. |
| #1002 places to claim | C03b | Gap: M2, M3. |
| #1003 recruiting | E04 | Gap: B1, M7, M9, M10. |
| #1004 share and preview | C04, E04 | Partial: no QR or Messenger target; Debugger run open (#1146). |
| #1005 join pages | P01, P02, P02a, P02b | Partial: #1146, #1156, m5, m7, M9. |
| #1006 join states | P03, P03b, P04 | Gap: B1, M9. |
| #1007 roster | R01, R02, R06 | Gap: M4, M5, M6. |
| #1008 Raven is ready | C04 | Partial: m4, M3. |
| #1009 overview and no-access | E01-E03 | Met, with M5 (activity feed). |
| #1010 co-leader invite, matrix | A05, S03 | Not met: B2, M8. |
| #1011 takeover | S03 | Met in code. Cannot be reached before B2 is fixed. n1. |
| #1012 account, free during beta | S01, S02 | Met. |
| #1013 empty states, drafts | X01, X02 | Partial: m2, m9. |
| #1014 copy check in CI | n/a | Met, with m10. |
| #1015 tokens in Settings | S05 | Met. |
| #1016 confirm step, audit | n/a | Met. |
| #1017 `create_faction_plan` | n/a | Met in code. The reply text is false until B2 is fixed. |
| #1018 `import_roster` | n/a | Met. |

## 6. What I checked and found sound

- **Access checks.** Every M1a plan route reaches `IPlanAccess.RequireAsync` through its service. A stranger gets 404.
  `RouteRoleMatrixTests` reads the live routing table, sends valid bodies, and counts only 403 and 404 as a refusal.
  The tests of the owner and co-leader controls are in it. I found no route without a check.
- **Waiting people see nothing.** `PlanAccess` counts a roster row only when it is `OnTheSide`, bound to the account, and the
  email is confirmed (`Auth/PlanAccess.cs:69-83`). (M4 is a different leak, through the roster route a player may call.)
- **Tokens.** Planning tokens, claim tokens, invite tokens and confirm tokens are random, SHA-256 hashed, and shown once.
  Revoke works at once (no cache). A Planning token reaches `/mcp` only. Token routes, email confirmation and account
  delete are interactive only, at the route gate and again in the service.
- **MCP.** `create_faction_plan` with co-leaders and `import_roster apply` need `RequireWrite` and a bound, single-use,
  ten-minute confirm token that fails when the plan changed. A dry run needs only read. The audit row is a filter, so a tool
  cannot skip it. The assistant gets only roster fields from an import, not phones or claim tokens.
- **SSRF.** Nothing in M1a fetches a user URL. The event site is saved, never loaded. `HttpTileFetcher` (map, M1b) is out of scope.
- **CSP.** `script-src 'self'`, `style-src 'self'`, one extra host `https://tiles.hexception.com` for images and connect only
  (`Infrastructure/Middleware.cs:23-26`). No other change. Share card tags are HTML-encoded.
- **Privacy.** `opforLeaderEmail` is staff only. Payment columns never leave the import library or reach storage.
- **Copy.** `node tools/copy-check.mjs`: 0 hits. The opposing side is OPFOR everywhere I looked.
- **390 layouts.** The roster, join and overview screens at 390 are one column and usable. The table is not the desktop table made narrow.

## 7. What must happen before release

1. Fix B1 and B2, with the tests named above, and add a test that fails if either returns.
2. Fix M1 to M11, or have Hex accept each one in writing in #1019 (M3, M8 and M10 could move to a named M1b issue).
3. Get master CI green (m1).
4. Re-run this review on B1, B2, M1, M2, M4 and M5 only, with the same throw-away tests.

---

## 8. Re-check after the fixes (2026-12-08, #1019)

Checked on `master` at `3917626`. A different session from the builders and from the first reviewer did this check.

### 8.1 Every Blocker and Major has a merged fix

| Finding | Issue | Fix PR | Status |
|---|---|---|---|
| B1 declined person rejoins | #1224 | #1233 | Fixed. New `Declined` state. A join from a declined row gets 409. |
| B2 no co-leader invite email | #1225 | #1234 | Fixed. The invite is sent by email. A failed send is reported. |
| M1 no short name, no side filter | #1227 | #1237 | Fixed. The side name is the filter when there is no short name. |
| M2 any joiner closes every place | #1226 | #1236 | Fixed. A claim by a person on the plan changes nothing. |
| M3 claim links thrown away | #1228 | #1238 | Fixed. Shown at import, new link per place, `/claim` page. |
| M4 players see declined people and account ids | #1226 | #1236 | Fixed. A player sees only rows that hold a place, with no status or account id. |
| M5 unit leaders see every address | #1226 | #1236 | Fixed. A squad or platoon leader sees only their own unit's addresses. |
| M6 "On the side" differs | #1229 | #1239 | Fixed. One rule in roster, overview and recruiting. |
| M7 guessable join slug, public names | #1230 | #1240 | Fixed. Random tail, and the places list needs a confirmed account. |
| M8 no remove, role or transfer UI | #1231 | #1241 | Fixed. Leader menu to remove a co-leader or hand the side over. |
| M9 "we email you" with no email | #1232 | #1242 | Fixed. The decision emails are sent. |
| M10 link close ignores event moves | #1232 | #1242 | Fixed. The close date moves with the event. |
| M11 unconfirmed account mails 500 | #1227 | #1237 | Fixed. A mail-out needs a confirmed email and has a daily cap. |

### 8.2 The fixes for B1, B2, M1, M2, M4 and M5 bite (section 7, step 4)

Method: I broke each fix on purpose in one working tree and ran the regression test of each fix. Then I restored the
code. I did not commit the broken code. Each test went red with its fix broken and green with the fix in place.

| Finding | Code broken on purpose | Test that went red |
|---|---|---|
| B1 | `RecruitingService.JoinAsync`: skip the `Declined` check | `RecruitingTests.A_declined_person_who_taps_the_link_again_stays_declined_and_the_cap_holds` |
| B2 | `StaffService`: do not send the invite email | `CoLeaderInviteTests.The_invite_email_names_the_side_the_sender_and_the_expiry` |
| M1 | `ImportService.OptionsAsync`: no filter when there is no short name | `ImportSafetyTests.A_plan_with_no_short_name_filters_the_export_by_its_side_name` |
| M2 | `ClaimService.ClaimByNameAsync`: revoke the place when the caller is on the plan (the old bug) | `ClaimByNameTests.A_member_of_the_plan_cannot_close_the_open_places` |
| M4 | `RosterListService.ListAsync`: no `OnTheSide` filter for a player | `RosterListTests.A_player_sees_only_rows_that_hold_a_place_and_no_status_or_account_id` |
| M5 | `RosterListService.ListAsync`: show every address to a unit leader | `RosterListTests.A_squad_leader_sees_the_addresses_of_their_own_squad_only` |

With the six breaks: 6 failed and 1 passed. The test that passed is `A_declined_person_sees_declined_and_holds_no_place`.
The filter also matched it, and no break touches it. On clean `master`: 7 passed.

My first M2 break did not bite. It let a person on the plan take the place. The database refuses that (one row per
address), so the place stayed open and the test stayed green. That break was not the old bug. My second break put back
the old bug (revoke the place), and the test went red. So the test guards the bug that the review found.

### 8.3 Milestone issues

All 29 milestone issues (#990 to #1018) are closed. All 9 fix issues (#1224 to #1232) are closed.

### 8.4 Master CI

`master` CI is green (runs on `fbab556` and `baec665`, 2026-12-08). The red rows in m1 were fixed in #1223.

### 8.5 Tracking compat

No change. The fix PRs (#1233 to #1242) change nothing in `airsoft-app`. The seven rules do not apply to this gate.

### 8.6 Minors and nits

The 12 Minors and 6 Nits do not block the release. BUILD-PLAN §6.2 asks only for Blockers and Majors to be fixed. This re-check did not track them one by one.

### 8.7 Where this file is

The issue names `design/2026-12/reviews/m1a-review.md`. The review was merged as `design/2026-12/REVIEW-M1A.md` in
#1221, next to the other milestone reviews. I kept it here and did not copy it.

### 8.8 Screenshots of every M1a board

The shots are in `design/2026-12/m1a-screens/`, 62 files. I took them with the harness (`pnpm shots`) against a local
stack of this branch. Each board has a 1440 shot, a 390 shot, or both. P02a also has a 320 shot.

The harness could not shoot A05, P01, P02a, P02b and P04 on `master`. Two fixes broke it:

- M7 (#1240) put a random tail on the join link. The harness still typed `raven-kestrel-ridge`. This PR asks the
  server for Raven's link (`ravenSlug` in `web/e2e/screens.spec.ts`).
- B2 (#1234) took the invite token out of the reply. The harness still read it there. This PR reads the link from
  the development outbox, as the invitee does.

Before the change, 6 harness tests failed. After it, all of them passed.

I held each shot next to its board. The screens match the boards in layout and copy, except for these:

| Board | Difference | Status |
|---|---|---|
| P01, P02a | No hero photo, no "About" or "Your ticket" block, no emergency contact field. | Known: m3, #1146, #1156. |
| C04, E04 | No Messenger, WhatsApp or Discord target. C04 has no QR and no "Email the N players". | Known: m4. |
| E01, E02 | "Send to Tracking opens in a later update" in place of "Review and send". | Known: m2. Comes with M1d. |
| S03 | Tabs are Staff and Danger zone only. No General or Visibility tab. | Known: M8 part. Not a release blocker. |
| R02 | One "No players yet" card in place of the three cards on the board. | New. Minor. |
| P04 | The "You joined" card is on the join page. The board has a full screen with "Open my Raven page" and the Tracking card. | New. Minor. |
| C05 | The phone form is the desktop form in one column. The board has a short phone header and fewer fields. | New. Minor. |
| A05 | The code is entered on the confirm page, not on the invite card. | New. Minor. |
| S01 | No "Email and notifications" or "Connected apps" in the side menu. | New. Minor. |

No difference is a Blocker or a Major. None shows leaders-only data to a player.

Boards with no shot:

- X02 (empty states) is a sheet of many empty states. R02 is its roster part. Unit tests cover the others
  (`MapPage.test.tsx`, `GameDayPage.test.tsx`, `RosterPage.test.tsx`). A machine cannot make one shot of the sheet.
- P02 (join page, signed in) has no ID in the harness. P02a and P01 show the same form.
