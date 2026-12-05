# BLUFOR Planning screens (2026-12, faction-leader rework): adversarial review 2

Reviewed: all 76 boards in `boards/` (viewed one by one), `README.md` (with §8), `BUILD-PLAN.md`, and the first
`ADVERSARIAL-REVIEW.md` for context only. Branch `design/2026-12-screens` at `41bd115`. Tracking ground truth:
`erichexter/airsoft-app` at `ce2853d` (the commit the docs cite, so no line drift). `TR/` = `services/FieldCoord.Api/`.
Contrast is computed from DS1 hex values and from pixels sampled off the PNGs (WCAG 2.x formula).

Walked: BARON alone (M01 → A03 → O02 → C01 → C02 → C03 → C04 → E01 → E04 → R01–R04 → H01 → B01 → MP1/MP2 → CM2 →
G01 → G02 → G02b → G04 → G03 → G05 → G06 → S03/S04); ATLAS (A05 → O01); KNOX (H03); VIPER (E03, B02, P05, P06); a
player with a text link and no account (P02a → P04 → P05 → MP3 → G08 → G11); a returning Tracking user; Dee Marsh,
year two (O02 → K01 → K02 → K03 → K04 → G10); and the ten edge cases in the brief.

## Verdict

**Not ready to build M1 as scoped. The first ten minutes of "Plan my side" are good; what comes after the send is
not in M1, and the handoff has a security hole.**

- The rework lands the main call. BARON gets a live recruiting link in about four required inputs plus a paste
  (event name, start, field, side name). Nothing blocks on the promoter or Red Cell. The landing page and O02 sell to a
  faction leader in their own words.
- **M1 is not a shippable "Plan my side" (B1).** Send update (G06), withdraw after sending, game day (G05), radio nets
  (CM2) and change requests (R05/P08) are all M2. But M1 boards show radio nets everywhere and link to change requests,
  and the beta faction will change its roster after the send. In M1 none of that can reach Tracking.
- **Anyone can claim a rostered email (B2).** Tracking's email confirmation is off. A rostered row binds to whoever
  registers that address first. Planning sends faction staff to Tracking as FactionLeader by email, so a stranger who
  registers `jo.park@…` first gets admin in Raven's game, including the right to end it for good.
- **The handoff promises Tracking behavior that does not exist.** "Signed in" counts (G03/G05) cannot be read before
  check-in. The invite email cannot be resent to one player. A role change through roster re-import overwrites field
  moves, which breaks Q5. "Leaders only" map points have no Tracking audience. Tracking requires 10-character passwords;
  four boards say 8. T0 as specified gets 403 for API tokens and shares one per-IP rate limit across all users.
- **Path B is light for year two** (K01 is one date, one hours field and one tick), but its gate screen lives in the
  online-only product, the field itself has no owner model, and K03 collects a legal waiver.

Counts: **2 Blockers, 17 Major, 26 Minor, 9 Nits.** Section 6 checks 41 Tracking claims: 9 are false, 13 are partly
true or need a caveat, 1 has a wrong line, 18 are true, plus 10 hidden Tracking rules the design misses.

The fixed items from review 1 hold. I did not re-open them, except where the rework undid one (noted inline).

---

## 1. Blockers

### B1. M1 cannot ship as "Plan my side, complete and shippable" (BUILD-PLAN §6.1, §6.4; G03, G06, G05, S04, CM2, B04, P05, P06, H03, G11, E01, G01, M01)

- **Problem:** BUILD-PLAN puts in M2 everything that happens after the first send: G06 Send update, G05 game day,
  S04 withdraw after sending, CM2 radio, R05/P08 change requests. But the M1 boards depend on them:
  - G03 (M1) shows "7 changes are not in Tracking yet · Review and send". That button opens G06, which is M2.
  - B04 print, P05 "Your radio nets", H03 "Hammer net FRS 1", G11 "Your nets: FRS 8, FRS 1", the E01 readiness row
    "Radio" and the G01 check "FRS 3 is used by two Raven nets" all read CM2 data. CM2 is M2.
  - P05 and P06 (M1) show "Ask to change squad". P08 and R05 are M2, so the link is dead.
  - M01 sells "Radio: … conflict checks, change log, CHIRP export" and "Announcements … with delivery results".
    Neither ships in M1.
- **Who it hurts:** BARON in the beta. He sends Friday 18:00 (the G01 default). Between then and 09:00 Saturday,
  players drop, KNOX moves people, and the schedule changes. In M1 he can only redo each change by hand in Tracking,
  and Planning then shows a wrong plan. If the event is cancelled after the send, he cannot withdraw from Planning.
- **Fix:** Move into M1 a minimal G06: roster add, remove (`POST …/members/{w}/revoke`, TR/Program.cs:749), move and
  role, briefing republish, start-time change and AO change. Also move S04 withdraw-after-send and a CM2 nets table
  without the change log or CHIRP. Hide "Ask to change squad" until M2, or move R05/P08 in too (both are small).
  Trim M01 to what M1 ships. Re-size M1 honestly; it grows by about 2 weeks.

### B2. A rostered email is claimed by whoever registers it first; staff rows carry admin (C02, A05, C03, R04, P02a, G01, G09 rows 3 and 5, S03)

- **Problem:** Tracking does not require email confirmation. `REQUIRE_CONFIRMED_EMAIL` defaults to false
  (TR/Program.cs:81-83), and the launch review says it is unset in prod. A rostered row with no account is matched by
  email to whoever signs up with that address (TR/Program.cs:371-375, TR/EventAccess.cs:198-207). Planning sends
  faction staff as FactionLeader rows keyed by email (G09 row 3). It also imports 158 pasted emails. A01/P02a make an
  account "when you continue" with no confirmation.
- **Who it hurts:** Raven. Discord names and Google Sheets leak emails. A Red Cell player who registers ATLAS's address
  before ATLAS does becomes FactionLeader in Raven's game. That account can see every position and order, invite people
  and end the game (NeedsAdmin, TR/EventAccess.cs:79). Ending is irreversible (TR/EventLifecycleEndpoints.cs:96). In
  Planning, the same trick claims a pasted player's place and joins Raven's roster under their name.
- **Fix:** Pick one.
  - (a) Turn on confirmation in Tracking, which changes the live 1.0.3 sign-up flow.
  - (b) Planning confirms the email before an account may claim a pasted row, a staff invite (A05) or a join. Send
    staff and players to Tracking only as rows already bound to a confirmed account. Mark unconfirmed rows "not
    confirmed" in R01 and G01, and send them without a role above Soldier.

  Either way, A01's "show you the email to check" must become a real confirmation step for anyone who claims a role.

---

## 2. Major

### M1. A messy paste is not designed, and Discord has no "export" (C03, E04, R02, R03, R04, M01, O02)

- **Problem:** C03 shows a clean CSV with a header row and every column. Real input looks different:
  - Discord has no form or export. The real Discord case is a sign-up channel, or a bot such as Raid-Helper or Apollo
    exporting names and Discord handles **with no email**.
  - A Google Form export has headers like `Email Address`, `Full name`, and `What's your callsign?`.
  - Copying cells from Google Sheets pastes tab-separated rows, not CSV.
  - Rows repeat when a player submits twice.

  Planning joins players by email (Q8), and Tracking roster import requires a callsign (agent check of
  TR/Program.cs:419-561). C03 has no path for rows with no email or no callsign. R03/R04 cover a CSV file but not a
  paste. R02 offers no paste at all. (README §8 item 3, still open.)
- **Who it hurts:** BARON, in his first two minutes. His Discord roster gives 176 names and 0 emails. Every row is
  "needs a look", and nobody gets the link.
- **Fix:** Add a C03b "messy paste" board. It detects headers and accepts TSV, CSV and one-name-per-line. It matches
  columns with a confidence mark, merges duplicate submissions, and splits "Full name" only when asked. Rows with no
  email are kept as unclaimed places, each with its own claim link BARON can DM. Callsign is optional at import and
  required before the send (G01 already checks it). Change "Discord export" to "your sign-up sheet or bot export". Put
  the paste option on R02 and E04 too.

### M2. Import emails everyone at once, with no choice (C03, C04, R01, R04)

- **Problem:** C03 says "Everyone gets an email with the Raven link." It fires on "Create Raven", two minutes into
  the product, before BARON has written anything. There is no toggle. R04 has the toggle ("Send the invite email now",
  ticked). R01 then shows a pasted player (BISHOP) as "Not invited", which contradicts C03.
- **Who it hurts:** BARON and deliverability. 158 emails from an unknown sender go to people who filled in a Google
  Form for him, not for BLUFOR. The Tracking review notes bounces and suppressions on the shared sending domain
  already. C04 also tells him to post the link in Discord, so players get it twice.
- **Fix:** In C03, add "Email them the Raven link now", **unticked**. Add "Email the 158 you imported" as a C04 next
  step. Use one rule on C03, R04 and R01.

### M3. Duplicate callsigns follow two rules, and the losing player is dropped (C03, C04, R04, G01)

- **Problem:** C03/C04 say a duplicate callsign row is imported and you "fix them after". R04 marks Ben Kerr (VIPER)
  as an error, "not imported", so he is not added at all. In a 300-player pool, duplicate GHOST, REAPER and VIPER
  callsigns are normal. Tracking rejects a duplicate on rename and code join (TR/Program.cs:723-727,
  TR/JoinCodes.cs:779) but **not on roster import**, so Planning is the only guard.
- **Who it hurts:** Ben, who signed up and is silently not on Raven. Also BARON, who must notice "3 errors" and
  re-import.
- **Fix:** One rule everywhere. Import the player and keep the callsign, marked "duplicate: needs a new one". Email
  the later sign-up to pick another callsign. The G01 check blocks the send until callsigns are unique; it already
  does. Also check Latin-1 and "not an email" (TR/CallsignRules.cs:23-28) at import.

### M4. Anyone with the Raven link joins Raven, including the other side (P01, P02, E04, S03, B02, MP3, G01)

- **Problem:** The link goes in a Discord server. At a 300-player event that server is often the promoter's, shared
  by both sides. "Raven staff approve each player" is unticked by default (E04). A Red Cell player who joins reads the
  OPORD, nets and map (S03: player = read). After the send they are in Raven's Tracking game with live positions. A
  player who filled in both sides' forms looks the same as a loyal one. README §8 item 5 ("nothing of Raven reaches
  anyone outside Raven") holds for the promoter, but not for a link anyone can open.
- **Who it hurts:** BARON's OPSEC, and the game.
- **Fix:**
  - Default to "Raven staff approve link joins that are not on your imported list". Imported emails stay automatic.
  - Add a "Joined by link, not imported" filter on R01.
  - Make the leaders' annex the default home for objectives.
  - On P01, add "Raven's plan is for Raven players. Joining both sides is not allowed at this event" (BARON edits).
  - Hex decides the default (section 8).

### M5. A co-leader cannot take over if BARON goes quiet (A05, S03, S01, S04, G01, G02, G02b)

- **Problem:** Only the owner does the first send, withdraws, deletes, or transfers ownership (S03 matrix and the
  "⋯" footnote). A05 tells ATLAS she can send updates "after BARON sends it". The scheduled send runs on BARON's
  personal API token. That token never expires, can be revoked only from an interactive session
  (TR/ApiTokens.cs:63,138-149,186), and stops working if BARON deletes his account. S01 says his plans "go to ATLAS",
  but says nothing about a scheduled send. In Tracking the reverse is true: ATLAS, as FactionLeader, **can** end
  Raven's game (TR/EventAccess.cs:79), while S03 says only the leader withdraws.
- **Who it hurts:** ATLAS and all of Raven when BARON's job, phone or health takes him out the week before the event.
- **Fix:** Let faction staff do the first send. The sender becomes the Tracking owner, which is how Tracking already
  works. Add "Ask to take over Raven": it notifies BARON and auto-approves after 72 hours with no answer. When ownership
  moves, move the scheduled send to the new owner's token and revoke the old one at the next interactive session. In
  S03, add the line "In Tracking, faction staff can also end Raven's game".

### M6. "Signed in to Tracking" counts cannot come from Tracking before check-in (G03, G05, G07, G09 row 14)

- **Problem:** `signedUp = m.UserId != null` (TR/Program.cs:925). For an email-rostered player, `UserId` is set only
  at check-in (TR/Program.cs:665-672) or on a code join (TR/JoinCodes.cs:850). A player who registered and downloaded
  the map Friday night still reads "not signed up" until they check in on game day. "Phone ready (key registered)" is
  that same check-in. Nothing reports "map downloaded".
- **Who it hurts:** BARON on Friday night. G03 shows "132 of 164 signed in", but the real number would be near 0. He
  presses "Remind the 32" and emails 150 players who are already set up.
- **Fix:**
  - Either add Tracking work: bind `UserId` on the first `/events/mine` email match and expose it.
  - Or relabel the G03/G05 counts as "Checked in" and show them only after the game starts.
  - Correct the G09 row 14 status and the README §3 row 15 status. They disagree today: "PARTLY" vs "Verified".

### M7. Tracking's invite email cannot do what G02, G03 and G05 say (G01, G02, G03, G05, G09 row 10, README §2 step 7)

- **Problem:** `POST …/invites` (TR/Program.cs:576-613) works like this:
  - It emails every unrevoked row with no `InviteSentAt`. That includes the owner, staff and asset rows.
  - It sends once per member and cannot target or resend one person. G05's "⋯ Resend the invite email" does not exist.
  - It sends nothing unless `RESEND_API_KEY` is set (it returns `emailConfigured:false`).
  - Its link is `APP_INVITE_URL`, whose default is a tailnet URL (:583), and it has no store links.
  - The sender is `airsoft@hexter.us`.
- **Who it hurts:** Players who lose the email, and players who click a dead tailnet link.
- **Fix:** Planning sends its own "Raven is in BLUFOR Tracking" email, with App Store and Google Play links, a
  per-player resend, and a deep link to the game. Use Tracking's invite only to mark rows invited, or add a Tracking
  resend route. Check the prod `APP_INVITE_URL` before the beta.

### M8. A role change through roster re-import overwrites field moves (G06, G09, README Q5, BUILD-PLAN §3.2)

- **Problem:** Tracking has no role route. Re-import is the only way to change a role, and it **overwrites the unit
  and callsign** of every row sent (TR/Program.cs:516-518). A null unit clears the unit. G06 sends "LYNX: Player →
  Squad leader" as a re-import. If Planning sends LYNX's Planning unit, any field move KNOX made in Tracking is lost.
  Q5 promises "Field moves made in Tracking win until the faction leader chooses".
- **Who it hurts:** Platoon leaders whose game-day moves silently revert, and players whose self-renamed callsign
  reverts.
- **Fix:** Planning reads `GET …/roster` first and resends each row with Tracking's **current** unit and callsign,
  changing only the role. Better still, add a small Tracking route `PUT …/members/{w}/role` (NeedsAdmin) to the
  additions list.

### M9. "Draw your AO from the event's field map" has no tool (M01, C01, C04, MP1, MP2, README §8 item 4)

- **Problem:** BARON gets a PDF or JPG field map from the promoter. Tracking's basemap takes only an https XYZ tile
  template with an ownership attestation (TR/AoConfigEndpoints.cs:157-173). It has no image overlay. MP2's sample base
  layer is "Kestrel drone survey (tile URL)", which a faction leader at someone else's field will not have. No board
  puts the PDF under the map. M01, C04 and MP1 all promise it.
- **Who it hurts:** BARON, who must eyeball the AO from a PDF in another window.
- **Fix:** Add a Planning-only trace layer to MP2. Upload the PDF or image, pin three points on Satellite, then set
  opacity. It is never sent to Tracking. Make Satellite the default base layer. Otherwise drop the promise from the
  copy.

### M10. "Leaders only" points and "Raven staff only" briefing sections have no Tracking audience (MP2, MP1, B01, G01, G09 rows 7 and 8)

- **Problem:** A Tracking POI audience is Faction, Platoon or Squad only (TR/Gameplan.cs:41,75;
  TR/GameplanEndpoints.cs:357-395). MP2's "Cache 1 · leaders only" either goes to all of Raven or is dropped. B01 lets
  a "Raven staff only" section be "In the Event briefing", but T1's audience is `all|leaders`. G09 row 7 says
  "Verified" without this caveat. (Review 1's B1 found the same kind of gap for orders.)
- **Who it hurts:** BARON. His cache location reaches every player's phone.
- **Fix:** In MP2, offer "Everyone on Raven / a platoon / a squad", plus "Leaders (Planning only, not sent)". Turn off
  the B01 Tracking toggle for staff-only sections. List in G01 what is **not** sent and why.

### M11. The event date moving has no path (C01, E01, P04, P05, MP3, G02, G02b, G06, G09)

- **Problem:**
  - **Before the send:** P04 and MP3 hard-code "Fri Dec 11" as the day Raven opens in Tracking. G02 schedules "Fri Dec
    11, 18:00 (the evening before)" as a fixed time. E04's link close date is fixed. E01, P05, P06 and X02 show "gate
    06:30", but C01 never asks for a gate time.
  - **After the send:** G06 has no "start moved" row, and G09/README §3 have no row for `PUT /events/{id}`. Tracking
    supports a reschedule and moves live invite codes with it (TR/EventLifecycleEndpoints.cs:61-72).
- **Who it hurts:** Players. A rain delay moves the event a week, and the scheduled send fires on the old Friday.
- **Fix:**
  - Add an optional gate time to C01.
  - Make the scheduled send "the evening before (moves with the date)".
  - P04/MP3 say "when BARON sends Raven to Tracking (we email you)" until a send is scheduled.
  - Add a G06 row "Start moved Sat Dec 12 → Sat Dec 19" and a G09 row for the edit call.
  - When dates change, offer a CM1 draft.

### M12. Faction staff have no way back to the plan (O01, O03, A05; README §8 item 9)

- **Problem:** O01 and O03 list "Sides I lead" and "I play in". ATLAS accepts on A05 and then has no group that holds
  Raven. The designer flagged this, and it is still open.
- **Who it hurts:** ATLAS, every time she opens BLUFOR. This matters most when she is taking over (M5).
- **Fix:** Add a "Sides I help plan" group, with role, to O01 and O03.

### M13. A returning Tracking user gets a second game and cannot reuse their map (O01, C01, C06, G01, G02, G09 row 1)

- **Problem:** A leader who already runs this event in Tracking has a game, an AO, a base layer and players who joined
  by code. Planning offers no way to link the plan to that game or copy its map. C06 copies only from past Planning
  plans. Send always calls `POST /events`, so a second game appears. Tracking has no limit on games per user, and
  nothing warns.
- **Who it hurts:** The user BLUFOR already has. Their players end up split across two games on game day.
- **Fix:** Add "Send into a Tracking game you own" to G01, picked from `/events/mine` where you are the owner, with a
  roster merge preview. Add "Copy the map from a Tracking game" to C06/MP2.

### M14. Path B's gate is drawn in the online-only product, and walk-ups need app, account and signal (K04, K03, G10, README §2, T4)

- **Problem:**
  - K04 is a Planning page (`/plan/e/…`). Planning is online only (Q13), and the offline gate record T4 is in Tracking.
  - A walk-up on K04 gets "Add and show Red's QR". To use it they must install Tracking, make an account (with
    signal) and redeem the code.
  - Code joiners arrive with a blank callsign and Soldier role, and no unit can be set on a code (TR/JoinCodes.cs:865;
    the unit Guid is never returned, TR/Program.cs:986-992). So K04's "FR0ST · squad Echo" does not reach Tracking.
- **Who it hurts:** Dee and her walk-ups at a field with poor signal.
- **Fix:** Put the gate in Tracking on Dee's phone (T4, works offline). Add the walk-up to the roster first (callsign,
  side, squad), then show a code. Otherwise say on K04 that it needs signal. Hex decides whether Tracking is required
  for path B players at all (section 8).

### M15. Path B: nobody owns the field, and K03 collects a legal waiver (K01, K02, K03; README §8 item 6)

- **Problem:**
  - K01 copies "Field map and rules … saved with Cedar Hill", but no board creates the field, lists its staff, or says
    who owns it if Dee leaves.
  - Year one ("Start from the template") has no board.
  - K03 asks "I have read and accept the field waiver". That is a legal record, and under-18 players (named on the same
    page) cannot accept it themselves. README §2 says waivers are not BLUFOR's.
  - K01 emails last year's 104 players the moment Dee clicks Create, before she checks the date.
- **Who it hurts:** Dee, Cedar Hill, and the field's liability.
- **Fix:**
  - Add a K00 "Cedar Hill Airsoft" field page: map, rules, field staff, and an owner who can be transferred.
  - Make the waiver a link to the field's own waiver, or a versioned record with a guardian step (Hex decision).
  - Send the K01 email on "Publish sign-up", not on Create.

### M16. Tracking requires 10-character passwords; four boards say 8 (A03, P01, P02a, K03)

- **Problem:** `o.Password.RequiredLength = 10` (TR/Program.cs:67). A03, P01 and K03 show the placeholder "8
  characters or more", and P02a's helper text says "8 characters or more."
- **Who it hurts:** The player on a phone from a text link, at the one step that must not fail.
- **Fix:** Say "10 characters or more". Validate on the client with the same rule. Read the rule from the server at
  build time so it cannot drift.

### M17. T0 `GET /auth/me` will not work as specified, and Planning's server shares one rate-limit bucket (BUILD-PLAN §3.1, §4 T0)

- **Problem:**
  - Every `bft_` API token gets 403 under `/auth` (TR/ApiTokens.cs:186). The plan's T0 says "Bearer or API token" and
    expects 401 for a token.
  - `/auth/*` is rate-limited per IP (login 30/min; `/auth/enter` 60/h). Planning's server calling `/auth/me` for every
    new token shares **one** bucket for all users.
  - `AppUser.DisplayName` is never set by any API (TR/Domain.cs:12), so `displayName` is null for every real user.
- **Who it hurts:** Everyone. When the Raven link opens and 100 players join in 10 minutes, Planning gets 429 from
  Tracking and signs players out.
- **Fix:** Put the route at `/me` (outside `/auth`) or exempt it from the API-token gate. Exempt loopback calls from
  the limiter, or give `/auth/me` its own per-user limit. Planning stores the name itself (A02). Add both to the
  contract tests.

---

## 3. Minor

1. **Organizer leftovers break "alone means alone".** G04 reads "AO boundary, grid, base layer: From the listing, set
   in Raven's game". X02 reads "then one mission per side". S02 shows "Events organized 6 · Largest event 312 players
   OP: KESTREL RIDGE", which BARON did not organize; Raven is 164. Fix: "From your map", "then your mission", "Sides
   planned · Largest side 164".
2. **Internal labels in user copy.** "(path B)" appears on O01, O02 and G05 ("deferred to path B"), and as a "PATH B ·
   SMALL-FIELD ANNUAL EVENT" chip on K01 and K02. X02 shows "(R02)". G03 says "key registered". Fix: drop them. Say
   "Run your field's annual event" and "Phone set up".
3. **One role, three names.** "Co-leader" (C02, E01, G01), "Faction staff" (R01, S03, S01), "Raven staff" (A05, E03,
   B01). S03's copy "Same as the leader, except delete the plan" contradicts its own matrix, which also excludes the
   first send and withdraw. Fix: use "co-leader" in all UI copy (players say it) and keep "faction staff" for the data
   model. Correct the S03 sentence.
4. **"Club" is not the word players use.** R03 maps the file's `team` column to "Club". US players say "team" (e.g.
   "Bravo-6"). Fix: name the field "Team".
5. **Sample numbers contradict each other.**
   - C03: "18 already on Raven are updated" on a plan created one step earlier, so nobody can be on Raven yet.
   - E04: "Last import: discord-raven-signups.csv · 41 added, 2 updated", but C03 was a paste of 158.
   - R04: 156/15/2/3, and an error on "row 207" of a 176-row file.
   - H03: platoon totals (27 + 7 + 92 + Command 3 = 129) do not match E01's "138 in a squad".
   - The BUILD-PLAN acceptance test "158 new, 18 updated" is therefore impossible on a fresh plan.

   Fix: one fixture, recomputed.
6. **G09 and README §3 are not "the same table".** G09 has 15 rows and README has 18. Withdraw, role change and the
   scheduled-send token are missing from G09, and row 14 shows a different status ("PARTLY" vs "Verified"). Fix:
   regenerate G09 from the README table, with the corrections in section 6.
7. **"Not sent: emails" is false** (G01 "Stays in Planning: Emails…", G09 footer). Roster import and invites are keyed
   by email. Fix: "Tracking gets each player's email to match their account. Never sent: emergency contacts, ticket
   numbers, join answers…"
8. **Gate time is shown but never asked.** E01, P05, P06 and X02 say "gate 06:30". C01 has no gate field. (Folded into
   M11.)
9. **C02 dead ends.** Ticking "Invite their leader to plan with BLUFOR too" shows no email field. "About how many" for
   the opponent has no stated use. Fix: reveal an email field when ticked. Label the count "for your briefing only", or
   drop it.
10. **C06 has no entry point.** C01 has no "Copy from a past plan" link. C06 says "Email last time's Raven players the
    new link from Recruiting", but E04 has no such action. Fix: add the link to C01 and the action to E04.
11. **Discord column mapping disagrees.** C03 maps Discord → "Discord name". R03 defaults `discord_name` to "Do not
    import". R01 has no Discord column. Fix: keep Discord name as an optional roster field shown to staff. A Discord
    handle is how BARON finds a no-email player (M1).
12. **O04 copy is from the Azure host.** "The server can take up to 20 seconds to wake up" describes the scale-to-zero
    Container App. The wolf-prime systemd service has no cold start. Fix: "Still loading…" plus Try again after 10 s.
13. **A04 "Session ended" is wrong twice.** It says "signed in somewhere else or 30 days passed". Tokens are stateless,
    so signing in elsewhere ends nothing, and the refresh token lasts 14 days (TR/RefreshTokenRotation.cs:28). "Email
    not confirmed" cannot happen while confirmation is off (see B2). Fix: "Your session expired."
14. **B01 "Field rules: Copied from the event's site · read only"** implies a scraper (an invented feature) and stops
    BARON from fixing a typo. Fix: "Paste or upload the event's rules"; editable.
15. **E02 says "the unit builder needs a computer"**, but H02 moves a player on a phone. Fix: "Building squads works
    best on a computer; you can move players here."
16. **H02 cannot reach the 2nd Platoon squads.** They are one line of plain text ("2-1 Lance 7/10 · 2-2 Arrow 0/10"),
    not tappable rows. Fix: tappable rows, collapsed by platoon.
17. **Lost connection mid-edit.** X01 keeps unsaved text "while the tab is open" only. MP2 autosaves ("saves as you
    go") and B01 saves by hand; the offline behavior of the map editor is not drawn. Fix: keep drafts in local storage,
    turn off Publish, Send and Schedule while offline, and add an MP2 offline state.
18. **Sending twice, and retries.** Units, POIs and zones have no idempotency key in Tracking (agent check). If a
    response is lost on a timeout, G04's "Retry sends the other 4" can duplicate the 8th point. Two staff can open G06
    at once. Fix: before a retry, read back from Tracking and match by name. Lock G06 to one sender, the way B01 locks a
    section.
19. **Hidden Tracking caps return 500, not 400.** These limits have no check in the handler:
    - A roster `unit` label over 32 characters fails the **whole** import (TR/FieldCoordDb.cs:100). "1st Platoon
      "Hammer" / 1-1 Viper" is 35.
    - Unit name over 64.
    - POI and zone label over 120.
    - Location over 200 ("Kestrel Ranch, Dripping Springs, TX" fits).
    - Order text over 1,000.

    Fix: Planning validates each limit at entry and in G01.
20. **Join codes.** The default code kind is "gate": 4 h, 30 uses. README's "expires start + 24 h" is true only with
    `kind:"invite"` (TR/JoinCodes.cs:103-132, :374-378). Code joiners get a blank callsign, the Soldier role and no
    unit, so "one code per platoon" does not place anyone. Fix: the G09 row says `kind:"invite"`. G03 says walk-ups
    "pick a callsign in the app" and are placed by staff.
21. **Map pack claims.** The default basemap pack is z13–16 with a hard ceiling of 16. Only an owner "Event map" pack
    goes to z18. Above 40,000 tiles the apps drop the top zoom; they do not refuse (Android OfflineTiles.kt:176-181,
    iOS EventMapStatus.swift:106-110). MP2 lets Satellite be chosen with a 13–18 slider. Fix: tie the slider to the
    layer type, and reword the MP2/G01 limit text.
22. **S04 withdraw.** It omits that ending a Tracking game cannot be undone (TR/EventLifecycleEndpoints.cs:96).
    Removing a player after the send has no row anywhere. Fix: add "This cannot be undone" to S04. Add a G06/G09 row
    for revoke (TR/Program.cs:749) to cover "I can't come" and "Mark not coming" after the send.
23. **Small phones.** Every phone board is 390 wide, and none is drawn at 320–360. At 360, K04's three stat cards, the
    P05 countdown line and the E02 tab strip will clip. Fix: add 360 variants of P02a, P05 and K04, and stack the stats
    at narrow widths.
24. **300+ roster.**
    - H01 scrolls platoons sideways ("Scroll right: 3 more platoons"). That does not scale to 10 platoons.
    - R01 has no column sort.
    - Tracking's invite email is unthrottled against Resend.

    Fix: add a platoon picker and collapse full squads in H01. Add sort in R01. Planning batches its own emails
    (NotificationWorker already batches by 100).
25. **Accessibility.** DS1 dark tokens pass AA (muted 5.35:1 on panel, link 6.09:1, warn 7.27:1, button text 4.75:1).
    Gaps:
    - H01 marks a full squad only by an amber "10/10" (H02 adds the word "full").
    - B02 and B03 mark changed sections with a blue dot and no text.
    - The copy icon inside the link field (C04, E04) and G05's "⋯" menus are about 16–20 px.
    - P03b's "No thanks" is a bare text button.
    - The print warn token #A86A12 is 4.43:1 on white.
    - The X01 scrim dims the offline banner to about 2.5:1.

    Fix: add "full" and "changed" text. Make targets at least 24 × 24 px (WCAG 2.2 2.5.8) or 44 px on phones. Use
    #9A6110 for print warn. Keep the offline banner above the scrim.
26. **Landing (M01/M02) sells to a faction leader, with gaps.**
    - It never says what players must do (make a BLUFOR account and install Tracking).
    - "Nobody else has to use BLUFOR" reads as if players don't. Write "The promoter and the other side don't need it".
    - It sells M2 features (see B1) and the PDF trace (see M9).
    - It shows no product screenshot.

    Fix: add one line "Your players: one account, one app, the map downloads at home", and one screenshot each of E01
    and G08.

## 4. Nits

1. C01: derive the time zone from the field, and keep the field editable.
2. "Nobody else needs BLUFOR" appears in some form on C01, C02, C04, E01, G01, P01 and S03. Seven reassurances read
   as defensive. Keep it on C01 and P01.
3. O01 says "Ready · 2 recommendations" and O03 says "ready, 2 to look at". Pick one.
4. C03 offers two ways to skip ("Start with just the Raven link" and "Skip for now"). Keep one.
5. CM1: the chip "STARTED FROM AN EVENT FACTS CHANGE" is clipped at the bottom.
6. B04 footer: "page 1 of 1 In the field" has no separator.
7. G02's "reminder at 06:00 on game day" arrives as players drive and the gate opens at 06:30. Send it at 20:00 the
   night before.
8. G06's "Players get these within a minute" is wrong: the apps poll, and orders have no push
   (TR/GameplanEndpoints.cs:62-125). Say "the next time their app checks in".
9. CM2/CHIRP: FRS channels need Part 95 FRS-certified radios. A Baofeng programmed from a CHIRP CSV is not one. Add one
   line under the CHIRP button.

---

## 5. The README §8 checklist, answered

| # | Check | Result |
|---|---|---|
| 1 | Alone means alone | Mostly yes. Three leftovers: G04 "From the listing", X02 "one mission per side", S02 "Events organized / 312 players" (Minor 1). C02's hook is unticked and soft. The other-side fields are optional. |
| 2 | Minutes to value | Four required inputs plus the paste: event name, start, field, side name. Can wait: time zone (derive it), end, event site, short name, color, cap, co-leaders, the whole opponent block, and the C03 column review when the match is certain. Under 2 minutes holds for a clean paste, but not for a real Discord list (M1). |
| 3 | Paste import | Not designed for messy input (M1). |
| 4 | Map without a listing | No PDF underlay (M9). |
| 5 | Raven privacy | Holds for the promoter. Fails for a public link (M4) and an unconfirmed email (B2). |
| 6 | Path B speed | Year two is about four actions (K01). The field ownership model is missing (M15), and the gate is in the wrong product (M14). |
| 7 | Path B must not slow path A | Holds. No path A screen reads K02 data. |
| 8 | Contrast, clipping, 390 | Contrast passes except Minor 25. CM1 chip clips. No board below 390 (Minor 23). |
| 9 | Staff group; switching sides | Both still open: M12. P05/P06 still do not say that switching sides means leaving Raven. Add "Playing for the other side? Give up your place here first." |

## 6. Claims about Tracking, checked against the code

At `ce2853d`. ✗ = false, ◐ = partly true or needs a caveat, ✓ = true.

### False

| Claim (where) | Code says |
|---|---|
| Passwords "8 characters or more" (A03, P01, P02a, K03) | `RequiredLength = 10` (TR/Program.cs:67) |
| "Signed in to Tracking" / "Phone ready (key registered)" counts before game day (G03, G05, G07) | `signedUp = UserId != null` (TR/Program.cs:925). `UserId` is bound only at check-in (TR/Program.cs:665-672) or a code join (TR/JoinCodes.cs:850). |
| "Resend the invite email" to one player (G05) | The invite is single-shot per member, with no target or resend (TR/Program.cs:576-613, `InviteSentAt` at :586) |
| "Leaders only" map point sent to Tracking (MP2, implied by G09 row 7 "Verified") | POI audience is Faction, Platoon or Squad only (TR/Gameplan.cs:41,75; TR/GameplanEndpoints.cs:357-395) |
| "Stays in Planning: Emails" / "Not sent: emails" (G01, G09) | Roster import is keyed by email (TR/Program.cs:417-418, unique (EventId, Email) TR/FieldCoordDb.cs:96) |
| Session ends when "signed in somewhere else or 30 days passed" (A04) | Tokens are stateless; the refresh token lasts 14 days (TR/RefreshTokenRotation.cs:28) |
| T0 `/auth/me` accepts "Bearer or API token" (BUILD-PLAN §4) | `bft_` tokens get 403 on every `/auth/*` path (TR/ApiTokens.cs:186) |
| Withdraw is the leader's alone (S03 matrix vs Tracking) | `end` is NeedsAdmin, so any FactionLeader or Marshal can end the game (TR/EventAccess.cs:79; TR/EventLifecycleEndpoints.cs:121-130) |
| Players are "told" when the first order or an update arrives (README §2, G02, G06 "within a minute") | A REST order makes no push of any kind (TR/GameplanEndpoints.cs:62-125); apps poll |

### Partly true or needs a caveat

| Claim | Caveat |
|---|---|
| Invite email to every player, "no code needed" (README §2.7, G02, G09 row 10) | Works for a player with no account. Sends nothing without `RESEND_API_KEY`. Default link is a tailnet `APP_INVITE_URL` (TR/Program.cs:583). Also emails the owner, staff and asset rows. Sender `airsoft@hexter.us`. |
| Join code: roster + 10%, ≤ 300, expires start + 24 h (README §2.7, G01, G03, G09 row 11) | The cap of 300 is right (TR/JoinCodes.cs:112). The expiry holds only with `kind:"invite"`. The default "gate" kind lasts 4 h with 30 uses (TR/JoinCodes.cs:103-115, :374-378). |
| One code per platoon for big sides (README §2.7, G03) | More codes work, but a code cannot place a unit. The unit Guid is never returned (TR/Program.cs:986-992). Code joiners get a blank callsign (TR/JoinCodes.cs:865). |
| Role change by roster re-import (README §3 row 13, G06) | It works, but it overwrites unit and callsign (TR/Program.cs:516-518). See M8. |
| Roster import sets callsign, unit and role (README §3 rows 3 and 5) | Callsign is required. Uniqueness and Latin-1 are **not** checked on import (they are on rename, TR/Program.cs:723-727). A unit label over 32 characters fails the whole import (TR/FieldCoordDb.cs:100). |
| Withdraw ends the game and deletes nothing (README §3 row 17, S04) | True, and irreversible (TR/EventLifecycleEndpoints.cs:96) |
| Scheduled sends on the leader's API token, "revoked when the game ends" (README §3 row 18, BUILD-PLAN §3.1.7) | Write scope reaches every route. But tokens never expire, have a cap of 50 per user, and can be revoked only from an interactive session (TR/ApiTokens.cs:63,138-149,186). |
| Map pack: zoom 13–18, warn above 12,000 tiles, refuse above 40,000 (README §2, MP2, G01) | The constants are right. But the default basemap pack stops at z16, and only the owner "Event map" pack goes to z18. Above 40,000 the apps drop the top zoom instead of refusing (Android OfflineTiles.kt:176-181; iOS EventMapStatus.swift:106-110). |
| Units, points and zones verified (README §3 rows 4, 7) | The routes exist, but there is no idempotency key, so a retry can duplicate (Minor 18). POI create is NeedsCommand (TR/EventAccess.cs:154), not admin. |
| Ranks above Soldier can invite (BUILD-PLAN §3.2) | For join codes, `CanInviteAsync` needs a UserId-linked row (TR/JoinCodes.cs:308-323). Email-rostered staff who have not checked in cannot mint codes. |
| "No CORS" (BUILD-PLAN §3.1) | CORS exists for the OAuth/MCP endpoints (TR/Program.cs:143) |
| T0 returns `displayName` (BUILD-PLAN §4) | No API ever sets `AppUser.DisplayName` (TR/Domain.cs:12); it is null for real users |
| Rostered email with no account links later with no code (G01, G02) | True only if the player signs up with **the exact rostered address** (TR/Program.cs:371-375). Anyone can do that; see B2. |

### Wrong line

| Claim | Fix |
|---|---|
| Move-player gate "EventAccess.cs:44" (README §3 row 12, G09 row 12) | :44 is a doc comment. The gate is TR/EventAccess.cs:73-125 (entry :85). BUILD-PLAN §3.2 already cites it right. |

### True (spot list)

- `POST /events`: any signed-in user, made owner and FactionLeader in one handler (TR/Program.cs:251-310). There is no
  per-user game limit. `StartsAt` is not validated beyond < 2100, so Planning must always send it.
- Staff via the role column (TR/Program.cs:491-492). A caller cannot raise their own role (:528-541).
- Event has `StartsAt` only (TR/Domain.cs:35).
- Boundary, grid and basemap routes (TR/AoConfigEndpoints.cs:29,31,38). The basemap must be an https XYZ template with
  attestation (:157-173).
- Orders are plain text, at most 1,000 characters, with no pin or edit (TR/FieldCoordDb.cs:163).
- First order route (TR/GameplanEndpoints.cs:63). `AuthorWireId` must be the caller's own.
- No unit rename (TR/CommandEndpoints.cs:21,54,63).
- No Planning link and no briefing or file feature today.
- `/auth/enter` signs in or creates (TR/AuthEnter.cs:26). Lockout is on (:70); Identity's default is 5 tries, 5 minutes,
  so A04's lockout copy is right.
- A02 "Not you? Undo (10 minutes)" exists (TR/AccountDeleteEndpoints.cs:178-233).
- Bearer 1 h / refresh 14 d / 120 s grace (TR/RefreshTokenRotation.cs:28,51).
- Web token in `localStorage['fc_token']`, and the refresh token is dropped (apps/web/src/api.ts:3-5,
  pages/Login.tsx:14).
- `CanAdminEvent` includes Marshal (TR/MemberCapabilities.cs:56).
- Tracking web tabs as drawn in G07 (apps/web/src/pages/EventLayout.tsx:46-54).
- A rescheduled game moves its live invite codes (TR/EventLifecycleEndpoints.cs:61-72).
- Tracking already rejects duplicate callsigns on rename and join (TR/Program.cs:723-727).
- iOS game switcher exists (apps/ios/AirsoftField/Home/GameSwitcherViews.swift:10). It is a flat list of today and
  upcoming games (FieldCheckIn/HomeGames.swift:150), so T6 is real work.
- `/auth/manage/info` already returns the email. T0 could start from it.

### Hidden Tracking rules the design misses

1. Email confirmation is off; the first registrant claims a rostered row (B2).
2. Per-IP rate limits: login 30/min, `/auth/enter` 60/h, join 240/h. Planning's server-side calls share one bucket
   (M17).
3. Roster import is upsert only. It cannot remove anyone (use `revoke`, TR/Program.cs:749), and a revoked row stays
   revoked when re-imported.
4. Re-importing the owner with a lower role demotes their row. Ownership still grants admin.
5. No idempotency on units, POIs or zones (orders have `clientId`).
6. The database caps listed in Minor 19 return 500.
7. API tokens: 50 active per user, no expiry, and create and revoke need a session.
8. The issuer of a join code cannot mint a role above their own (TR/JoinCodes.cs:339-350). No invite-kind code can be
   made for an Ended game.
9. Event `WireId` is max + 1 under a unique index with no retry, so two concurrent `POST /events` calls can return 500.
   The send job must retry on 500.
10. No cap on members per game. The body limit is Kestrel's default 30 MB, so a 300-row roster import is fine.

## 7. BUILD-PLAN checks

**Is M1 a shippable "Plan my side"?** No (B1). With G06-min, S04-after-send and a CM2 nets table added, yes. Its
acceptance test "158 new, 18 updated" also cannot pass on a fresh plan (Minor 5). Add these acceptance tests:

- A rostered staff email that nobody confirmed cannot gain FactionLeader (B2).
- A role change after a field move keeps the move (M8).
- A 320-wide join on P02a.

**Does the Tracking additions order hold?** Partly. Change it to:

1. **T0, fixed per M17.** Route outside `/auth`, loopback exempt from the limiter.
2. **T1 server, and the iOS/Android 1.0.4 submission, before T9.** App review is the critical path, and T9 is a
   1,363-line move across React 18/19 that can slip without blocking anything. Until T9 lands, MP2 can embed
   Tracking's editor against a Planning adapter or a draft game.
3. **New: "bind `UserId` on the first sign-in match"** (M6), or accept "Checked in" only.
4. **New: a role route `PUT …/members/{w}/role`** (M8), or the read-then-resend rule.
5. **T5 unit rename moves up.** It is one route, with no migration, and G06 greys it out today.
6. **New, or a Planning-side workaround: invite resend and store links** (M7).
7. T7, T3, T2, T8 and T10 as listed. Then T6, and T4 if wanted. T4 must be the home of K04 (M14).

Also check the prod `APP_INVITE_URL` and `RESEND_API_KEY` before the beta. Decide `REQUIRE_CONFIRMED_EMAIL` (section 8).

## 8. Only Hex can decide

1. **Email confirmation.** Turn on `REQUIRE_CONFIRMED_EMAIL` in Tracking (this changes the live 1.0.3 sign-up), or
   have Planning confirm emails before a claim (B2). My default: Planning confirms, and Tracking follows after 1.0.4.
2. **M1 scope.** Grow M1 by about 2 weeks to include G06-min, withdraw-after-send and the nets table, or run the beta
   with the stated rule "after you send, change things in Tracking". My default: grow M1.
3. **Link joins.** Approval on by default (safer, more work for BARON), or open (OPFOR can join) (M4). My default:
   approval only for joins not on the imported list.
4. **First send by faction staff**, and a 72-hour takeover rule (M5). My default: yes to both.
5. **Path B players.** Must every player at a 4-hour, 80-player local game install Tracking and make an account?
   Should BLUFOR record waiver acceptance at all (M14, M15)? My default: Tracking optional for path B players; waiver
   as a link only.
6. **Sending into an existing Tracking game** that the leader already runs (M13). My default: yes, owner only, with a
   merge preview.
