# BLUFOR Planning screens (2026-12): adversarial review

Reviewed: all 64 boards in `boards/`, `README.md`, `REQUIREMENTS.md`, `PROJECT-CONTEXT.md`, and the BLUFOR Tracking
code in `erichexter/airsoft-app` at `ce2853d` (server `services/FieldCoord.Api`, clients `apps/web`, `apps/ios`,
`apps/android`). Contrast ratios are computed from the DS1 hex values (WCAG 2.x formula). Paths in the Tracking
evidence are relative to `airsoft-app/`; `S/` means `services/FieldCoord.Api/`.

## Verdict

**Not ready to build the handoff. The Planning-only screens are close.**

- The product split is right, and the code backs the biggest call: Tracking has no faction level and no way to hide
  one side from the other inside one game, so **one Tracking game per faction is correct** (`S/Hierarchy.cs:34`,
  `S/VisibilityCore.cs:24-52`).
- The Go-live boards (G01–G09) promise Tracking behavior that does not exist. Orders cannot be pinned, edited or
  given a kind; they are plain text up to 1000 characters. Join codes run out at 30 or 100 uses. Tracking never
  tests the tile URL, so the drawn base-layer failure cannot happen and the real one is silent. The event map pack
  stops at zoom 18, not 19. Roles cannot be set through the unit call.
- Planning itself leaks the other side: map points, radio nets and the conflict checker show OPFOR data to BLUFOR
  leaders. That removes the reason for one game per faction.
- Several people get stuck: the waitlisted player, the player who gets a text link on a phone with no account, the
  marshal who must see both sides on game day, and the organizer who must cancel after go-live.

Counts: **4 Blockers, 19 Major, 22 Minor, 12 Nits.** Section 5 checks 32 claims about Tracking: 21 are false,
partly false or not built yet, 3 are unverified, 7 are true (or correctly marked as new), and 1 is a hidden rule
the design misses.

---

## 1. Blockers

### B1. Briefing sections cannot become "pinned orders" as drawn (B01, G01, G02, G04, G06, G07, G08, G09)

- **Wrong:** The design sends each "In Tracking" briefing section as a pinned order, pins "Download the map before
  you drive out" first, sends the radio plan as "the Comms order", and says a later edit "updates the pinned order"
  (G06). Tracking orders support create, list, ack, acks and retract only. They have no pin, no kind and no edit.
  The body is plain text, at most 1000 characters. The audience is Faction, Platoon or Squad: there is no
  "leaders only". (Evidence in section 5, claims 3–5.)
- **Who it hurts:** The organizer. The B01 Mission section has headings, a list and a PDF. The Schedule is a table.
  "Rules and safety" will pass 1000 characters. In Tracking these arrive broken, cut off or refused. A "Leaders
  only" section marked In Tracking would go to the whole faction. Each G06 "edit" becomes a retract plus a new
  order: players see a second order and their acks are lost.
- **Fix:** Pick one before build.
  - (a) Add to the Tracking API: a `pinned` flag with a sort position, `PUT /orders/{id}` with a version, a Markdown body
    of about 20 KB, a leaders audience, and file attachments. Then the boards stand.
  - (b) Keep the API. In B01, change the toggle to "Send a short version to Tracking" with its own plain-text box
    and a live "812 / 1000" counter. Turn the toggle off for Leaders-only sections ("Tracking cannot limit an order
    to leaders"). In G06, say "Players get this as a new order. The old one is withdrawn and its acks are
    cleared." In G01, G02 and G04, change "pinned" to "first order".

### B2. Join links and gate QR stop working before everyone is in (G01, G03, G05, G09, M01)

- **Wrong:** G03 shows one invite link and one gate QR per faction for 164 and 148 players. Tracking's gate code
  defaults to **30 uses**, the invite code to **100 uses**, and both cap at **300** (`S/JoinCodes.cs:111-115,
  171-172`). The invite expires **24 hours after the game start**, not "until the game ends" (`S/JoinCodes.cs:
  117-131`): for this Sat 07:00 to Sun 13:00 event it dies Sun 07:00. G03 also shows a gate QR image in Planning
  that expires 4 hours after it is made (`S/JoinCodes.cs:103`), with no time on it, so an organizer who prints
  it on Friday prints a dead code.
- **Who it hurts:** Players on game day. The 31st Raven player at the gate reads "That code has already been used
  the maximum number of times" (`S/JoinCodes.cs:226`). On Friday night the 101st player cannot join from the
  email. A faction over 300 (REQUIREMENTS §8 allows 750–800 per event) cannot use one code at all.
- **Fix:**
  - G09: Planning sends `maxUses` = faction roster + 10% on every code. Above 300, make one code per platoon (codes
    already carry a unit, `S/JoinCodes.cs:64-68`), which also drops each player into the right unit.
  - G01, G03: replace "until the game ends" with the real time ("Works until Sun Dec 13, 07:00"). Show "uses left"
    under each link.
  - G03: do not show the gate QR image in Planning. Keep only "Open the gate QR in Tracking" and "Make it on game
    morning; it lasts 4 hours".
  - Check first whether a rostered email links to an existing account without a code. If it does, rostered players
    need no shared link; the link is only for walk-ups. Say that in G02.

### B3. The drawn base-layer failure cannot happen; the real one is silent (G04, G02, G03, MP1, MP2)

- **Wrong:** G04 shows "Tracking could not load the tile URL (HTTP 403)" at go-live. The Tracking server never
  fetches the tile URL. `PUT /basemap` accepts a bad URL. Only the Tracking web editor probes it
  (`apps/web/src/pages/BaseLayerPanel.tsx:57`). G04 also shows the join email "Sent to 312" while the base layer
  and 5 of 12 points failed.
- **Who it hurts:** Players. They download the event map at 18:01 on Friday. The pack has no drone imagery (or the
  tiles 403 on the phone) and 5 points are missing. After the organizer's retry nobody tells them to download
  again. They find out at the field with no signal.
- **Fix:**
  - MP2 and G01: Planning fetches one tile at the AO center at the lowest and highest zoom when the base layer is
    saved and again in the G01 check. A failed probe is **Required**, not recommended.
  - G02 and G04: send the join email only after boundary, base layer and points all succeed. If any map part
    changes after players could have downloaded, G03 and G06 must send "The event map changed. Open Tracking and
    download it again" and post it as an order.
  - G04: rename "Retry log" to "Go-live log".

### B4. Planning shows each side the other side's plans (MP2, MP1, CM2, S03, B01, B02, G09)

- **Wrong:** One game per faction exists so "a side never sees the other side's players" (C02). Planning breaks it:
  - Map points have a type but no side (MP2). G09 sends all 12 to both games, so Red Cell gets FOB North and Raven
    gets FOB South.
  - The radio plan is one table for both sides. S03 gives platoon and squad leaders "view all". CM2's conflict
    banner names the other side's net and frequency, and the change log lists both sides' edits to both faction
    leaders (R. Shaw sees Hex's Anvil change).
  - B01 Mission is "All players" but holds Red Cell's objective. B02 silently leaves it out. One of the two boards
    is wrong, and the editor gives no warning.
  - Files have audiences (MP1) but points, zones and nets do not.
- **Who it hurts:** Both factions and the organizer's credibility. A Red Cell squad leader learns Raven's spawn and
  command frequency a week early.
- **Fix:** Give every point, zone, net and file the same audience control as briefing sections: All sides /
  Raven / Red Cell / Organizers only. G09 sends each game only its side's items plus "All sides". A faction
  leader's conflict message says "149.000 is used by another side. Pick another" without naming the net. Filter
  the change log by faction. S03: "view all" becomes "view own faction". Add a check to G01: "3 items are visible
  to both sides: FOB North, FOB South, Mission. Check them."

---

## 2. Major

### M1. Organizer, co-organizers and marshals see one side at a time on game day (G03, G07, G09, S03, O01)
- **Wrong:** S03 has a marshal for "both factions" and co-organizers for the whole event. G09 has no row for the
  event team, so nobody but the creator is put into either Tracking game. Tracking orders and points must be
  authored by the caller's own roster row (`S/GameplanEndpoints.cs:73,270`), so the organizer must be a member of
  both games and shows on both sides' rosters. "Open in Tracking" (G03, O01) does not say which game opens.
- **Who:** Marshals and organizers, who run the live event.
- **Fix:** G09: add rows. Organizer and co-organizers become FactionLeader in every game; marshals become Marshal in
  every game. G03 and O01: "Open in Tracking" opens a picker (Raven / Red Cell). Q3 stays open (see section 6),
  but draw how a marshal switches games on the phone.

### M2. "Live" means three different things (O01, O03, G03, G04, G05, G07)
- **Wrong:** From Fri 18:00 Planning says "LIVE IN TRACKING". At the same moment Tracking says "SCHEDULED" (G07;
  `S/Domain.cs:110`), and Tracking's own "Live" tab is the in-game map. O03 shortens it to "LIVE".
- **Who:** Organizers and players who read "Live" on Friday night and think the game started.
- **Fix:** Planning mirrors Tracking's state: "In Tracking · starts Sat 07:00" while Scheduled, "Live in
  Tracking" only when Active, "Paused", "Ended". Rename the sidebar item "Go live in Tracking" → "Tracking" after
  go-live.

### M3. A scheduled go-live has no state (G02 → G03)
- **Wrong:** G02 "Schedule go-live" for Fri 18:00, then G03 is already live. There is no board for the 30 hours in
  between: no chip, no "Scheduled for Fri 18:00 · Change · Cancel", no rule for edits made before 18:00, no rule
  for a required check that breaks (leader removed, AO deleted) before 18:00.
- **Who:** The first-time organizer who scheduled it on Thursday and keeps editing.
- **Fix:** Draw G02b: sidebar chip "GO-LIVE FRI 18:00", a banner on every page, Change time / Cancel, "edits until
  18:00 go in automatically", and "Go-live is on hold: Red Cell has no leader" with an email to the organizer.

### M4. After go-live, many Planning changes have no path to Tracking (G06, G07, R05, P08, E04, H01, S03)
- **Wrong:** G06 only shows moves, a briefing edit and a point. Missing:
  - Conflicts. G07 says leaders' field moves stay in Tracking, but G06 can overwrite them with no warning.
  - Changes Tracking cannot take: unit rename (no endpoint, `S/CommandEndpoints.cs:21,54,63`), role change (only
    by roster re-import, `S/Program.cs:543-545`), side switch (leave one game, join another), add or remove a
    faction (H01 "Add faction"), new end time.
  - Faction leaders may edit their roster (S03) but cannot send, so their changes wait on the organizer.
  - R05 and P08 email "approved" while the player's Tracking squad does not change until someone sends.
- **Who:** The organizer editing on Friday night; the player told "approved" who sees the old squad.
- **Fix:** G06: a conflict row ("RANGER: you put him in 1-2, KNOX moved him to 1-3 in Tracking at 07:40. Keep
  Tracking / Use Planning"). Grey out changes Tracking cannot apply, with the reason. Let faction leaders send
  their own faction. R05/P08 email after the send, or say "approved, reaches Tracking when the organizer sends".
  Side switch after go-live: draw it (remove from one game, invite to the other, new join link).

### M5. Event times have three sources of truth (C01, C04, G01, CM1, P05, P06, G06)
- **Wrong:** C01 has a start date, "Gate opens" and an end date, but no start time and no end time. G01 shows
  "Sun Dec 13 13:00", which nobody entered. Tracking stores only a start time, with no end and no time zone
  (`S/Domain.cs:35`). CM1 moves the gate to 06:30 by announcement, but P06 shows that announcement beside a
  countdown to 07:00. G06 changes the gate as briefing text.
- **Who:** Players who drive to a 07:00 gate that opened at 06:30.
- **Fix:** C01: Gate opens, Game starts, Game ends (date + time each). One edit point for times; editing it offers
  "Tell players" (prefilled CM1) and updates countdowns, the sign-up page and the next Send update. Send the game
  start to Tracking as `StartsAt`; state that Tracking has no end time.

### M6. Zoom range and pack size do not match Tracking (MP1, MP2, G01, G02, G07, G08)
- **Wrong:** Planning offers zoom 13–19 and says the pack is about 180 MB, with a 500 MB warning. Tracking's event
  pack stops at zoom 18 (`apps/android/app/src/main/kotlin/com/airsoft/field/map/OfflineTiles.kt:68`, iOS
  mirrors it). Tracking estimates 50 KiB per tile and warns at 12,000 tiles (about 614 MB), refusing at 40,000
  (`OfflineTiles.kt:55-62`). For a 2.4 km² AO, zoom 13–19 is roughly 1,000 tiles (about 50 MB), not 180 MB.
- **Who:** Players told "180 MB, do it on Wi-Fi" in G02 while G08 shows a different number; organizers who pick
  z19 and do not get it.
- **Fix:** Cap the slider at 18. Use Tracking's formula and thresholds (tile count × 50 KiB; warn above 12,000
  tiles, block above 40,000), ideally from a shared package, so G02 and G08 show the same number.

### M7. A first-time organizer cannot get a drone survey onto the map (MP1, MP2, C06)
- **Wrong:** MP2 picks "Kestrel drone survey" from a list. MP1 says "tile URL set · credit set". Tracking needs an
  https XYZ tile URL with `{z}{x}{y}` (`S/AoConfigEndpoints.cs:15,175-179`). Organizers have a GeoTIFF or a JPEG
  from the drone app, not a tile server. Nothing says how to get from one to the other.
- **Who:** Persona 1, stuck on the first map step.
- **Fix:** MP2: base-layer choices "Satellite (default)", "Topo", "Upload a drone or field map (GeoTIFF, MBTiles,
  KMZ)", "Advanced: tile URL". If upload is not in v1, say so and link a how-to. Replace "credit" with "Map
  credit (shown on the map)".

### M8. Check-in depends on a record Tracking does not have, and the name is taken (G05, M01, M02, G09)
- **Wrong:** G05 counts "at the gate" from gate scans. Tracking has no gate-scan record. A gate code is a join code;
  a player already in the game who scans it is not recorded. Tracking already has `checkedIn`, which means "the
  phone registered a key" (`S/Program.cs:925`). M01 and M02 sell "scan in at the gate" today.
- **Who:** The organizer reading G05 on game day; anyone comparing Planning "checked in" with Tracking "checked in".
- **Fix:** Rename to "Gate scan" / "At the gate". Mark G05 "needs Tracking API (Q7)" in the README and remove the
  claim from M01/M02 until it ships. Until then, G05 can show "Joined" and "Phone ready" (keyIssuedAt), which do
  exist.

### M9. The readiness check says "leaders set" when they are not, and the sample data contradicts itself (E01, E02, G01, H01, H03, R01, G07, P06, B04)
- **Wrong:** E01 ticks "Factions & units: leaders set". H01 and H03 show 2nd Platoon "Anvil" with no leader and 2-2
  Arrow with no squad leader. Other drift:
  - H01 platoon totals do not add up: Hammer 26/30 but its squads hold 27; Anvil 22/30 but its squads hold 7.
  - G07 says Raven has 3 platoons and 10 squads; H01 and H03 show 2 platoons and 5 squads (G04's 5 platoons
    only works with Raven = 2).
  - KNOX is "made Squad leader, 2-1" in E01 but is 1st Platoon leader in R01, H01 and H03; 2-1's leader is LYNX.
  - TANK, FLINT, ROOK, HAWK and ECHO are "Not assigned" in H01 but in squads in R01, H03 and P06.
  - SAGE is in Command HQ (H01) and in 1-3 Saber (H03).
  - B04, printed for VIPER, leaves out the Viper squad net (148.300) that CM2 and P05 list.
  - BARON's team is "Task Force Raven" (R01), the faction name.
- **Who:** Build agents, who turn sample data into fixtures and tests; organizers, if the readiness rule really
  ignores empty leader slots.
- **Fix:** One fixture file for all boards. Define the rule: "every platoon and squad has a leader" is a
  Recommended item that lists the gaps ("2nd Plt, 2-2 have no leader"). Rebuild H01, G07, E01, B04 from it.

### M10. The waitlisted player has no screens, and nobody can drop out (P03, P04, P05, P06, E04, R01)
- **Wrong:** P03 shows "Join the waitlist" and stops. Missing: "You are #4 on the Red Cell waitlist", "A place
  opened: confirm by Thu 18:00", "The offer expired", and "Moved from the waitlist: you are in". No player board
  has "I can't come / give up my place", so places only open when the organizer removes someone. E04's 48-hour
  window runs past sign-up close (Dec 10), go-live (Dec 11) and the start (Dec 12).
- **Who:** Persona 5.
- **Fix:** Draw P03b–P03e (position, offer with countdown, expired, moved). Add "Give up my place" to P05/P06 with
  a confirm. Offer window = min(48 h, time to sign-up close, time to go-live). Waitlist moves after go-live join
  the Send update list.

### M11. The text-link player path on a phone is not drawn, and the account step asks twice (P01, P02, A02, A03)
- **Wrong:** Persona 3 opens a texted link on a phone with no account. P01 is desktop. P02 is mobile but already
  signed in. A02 (after a new account) asks callsign and name, then returns to the sign-up form, which asks
  callsign again. A03 (mobile) drops A01's "New email? We make your account when you continue", so a new player
  looks for a Create account button that is not there. P01 has no Name field.
- **Privacy copy disagrees:** A02 says your name is seen by "organizers and your squad". P01 says "other players in
  this event". REQUIREMENTS §9 says all players.
- **Fix:** Draw P02a: mobile, signed out, account fields first, then side and questions on the same page, no A02
  detour (ask Name on the sign-up form; callsign once). Put the new-account hint on A03. Use one sentence
  everywhere: "Players on your side see your name, callsign, team and squad. Organizers and your leaders see your
  email."

### M12. The "default callsign for Planning and Tracking" does not exist in Tracking (A02, P07, S01, P02)
- **Wrong:** Tracking accounts have only a display name (`S/Domain.cs:10-14`). Callsigns live on each game
  membership; a new member gets `Player-XXXX` (`S/CallsignDefault.cs:17`). A02 also states "2–16 letters or
  numbers"; Tracking allows up to 32 Latin-1 characters (`S/CallsignRules.cs:26-33`). The default callsign is
  edited in two places (P07 Profile, S01 Account).
- **Who:** Returning Tracking users whose callsign is per game today; players who pick an 18-character callsign in
  Tracking that Planning then rejects.
- **Fix:** Add `defaultCallsign` to the Tracking account (Q7 list) or drop "and Tracking" from the copy. One rule
  in both products. One profile page: merge P07's left card into S01 and keep P07 for the per-event loadout.

### M13. Duplicate callsigns and cross-side moves are not handled (R01, R03, R04, P01, P02, G01)
- **Wrong:** Tracking's roster import does not check duplicate callsigns and the database has no unique index
  (`S/FieldCoordDb.cs:92,96`), but its join path refuses one with 409 (`S/Program.cs:727`). R04 does not say
  what a duplicate is. R01's bulk bar shows "3 selected" across Raven and Red Cell with "Move to…" enabled.
- **Who:** Players who end up as two GHOSTs on one map, or who cannot join because a rostered player has their
  callsign.
- **Fix:** Rule: a callsign is unique within a faction. Check it in R04 (error, not warning), inline in P01/P02,
  and in G01 (Required). R01: disable "Move to…" when the selection spans sides, or ask "Move 1 Red Cell player
  to Raven?".

### M14. Cancel event, delete faction, delete account: undrawn and contradictory (S03, C02, H01, S01, A04)
- **Wrong:** S03 has a "Danger zone" tab with no board. C02 and H01 have "Remove" on a faction with no rule for its
  players. Account deletion has three rules: A04 "Events you organized stay with your co-organizers"; S01 "give
  them to a co-organizer first, or they are deleted too"; Tracking moves each owned game to the highest-ranking
  member, else deletes it (`S/EventDeletion.cs:18-40`). Deleting a Tracking game removes every row
  (`S/Program.cs:397-413`).
- **Who:** Organizers who must cancel for weather after go-live; 312 players who drive out anyway.
- **Fix:** Draw "Cancel event": before go-live (email, close sign-up), after go-live (email + Tracking order
  "Event cancelled", then end both games with `POST /events/{id}/end`; never delete). "Remove faction": blocked
  while it has players ("Move or remove 148 players first"). One account-deletion rule in both products, shown
  in S01 with the list of events and who gets each.

### M15. REQUIREMENTS §8 "view maps and PDFs offline" now has no home (MP1, MP3, B01, B02, G01, G09)
- **Wrong:** Files and briefing attachments are "for reading and printing before the event". Planning is online
  only. Tracking has no file storage (Tracking "assets" are LoRa trackers, `S/AssetEndpoints.cs:5-20`). G01 and
  G09 do not list files as sent or as staying.
- **Who:** A player at the field who needs the scoring sheet or the night-op sketch.
- **Fix:** Hex decides one: add order attachments to Tracking (and send files there), or change §8 and give MP3
  and B03 a "Save to phone" action plus "Print" with the copy "Save it now; this page needs signal". Either way,
  G01 and G09 must list files.

### M16. Contrast and color fail in shared tokens (DS1, DS2, every board)
- **Wrong:**
  - White on the primary button `#3D7DFF`: **3.77:1**. Fails AA 4.5:1 for 15 px labels. That is every primary
    action in both products.
  - Accent link text on panel: **4.37:1**. Fails for the 13–14 px text links (Edit, Open, Fix, Change, Assign).
  - Input and card borders `#2A2E39` on panel: **1.21:1**. Fails the 3:1 rule for control edges (WCAG 1.4.11).
  - Faction blue vs accent: **1.18:1**. Faction red vs error: **1.15:1**. Raven chips look like links; Red Cell
    text looks like an error (CM2 "Red Cell command" in a conflict row, S03 scope, B01 audience).
  - R06 shows the faction only by avatar color.
- **Fix:** Darken the button fill to about `#2F6BEB` or use near-black text on it (both pass). Raise link size to
  15 px or lighten links to `#6B9BFF`. Raise input borders to about `#4A5163`. Move faction colors off the
  semantic hues (for example Raven teal, Red Cell orange) or always pair them with a text chip. R06: add the
  faction name under the callsign.

### M17. The radio defaults tell players to transmit where they may not (CM2, P07, B04, O02)
- **Wrong:** Sample nets are 148.000–151.625 MHz. CM2's default allowed band is "136–174 MHz VHF". P07 tells the
  player "Can you set 148–152 MHz?" next to a Baofeng UV-5R. In the US, 148–150.8 MHz is federal spectrum and
  150.8–152 MHz is licensed land-mobile. A UV-5R is also not certified for FRS or MURS.
- **Who:** Players who follow the copy; the organizer and Hexception, who wrote it.
- **Fix:** Default allowed channels by region. US: FRS/GMRS channel list (462.5625–467.7125 MHz; GMRS needs a
  license, $35 for 10 years, covers family), MURS (151.820, 151.880, 151.940, 154.570, 154.600 MHz). EU: PMR446
  (446.00625–446.19375 MHz, 16 channels). Licensed ranges (amateur 2 m 144–148 MHz) only by opt-in with "every
  operator needs a license". Check channels, not just ranges. Remove the P07 hint. Use legal values in all
  sample data and the "Weekend milsim" template.

### M18. Event-team onboarding and two editors at once are not designed (C02, C04, S03, B01, H01, R01)
- **Wrong:** C02 sends the faction-leader invite while the event is still a draft. No board shows the invitee's
  email, the accept page or what they see first. S03 "Add person" has no dialog. Nothing covers two co-organizers
  editing the same briefing section or dragging the same player.
- **Who:** Persona 4 (co-organizer, faction leader).
- **Fix:** Send team invites at Publish, or ask "Send the invite now?". Draw the accept page. Add a section lock
  ("Sam is editing Mission") in B01 and "This changed since you opened it. Reload" for roster and units.

### M19. Leader navigation and permissions disagree across boards (H03, B02, DS2, E03, S03)
- **Wrong:** DS2 says leaders get the player menu plus Factions & units. B02 (VIPER, squad leader) matches. H03
  (KNOX, platoon leader) gets Overview and Announcements and loses My assignment. E03 blocks VIPER from an unnamed
  page with "Only organizers"; REQUIREMENTS §9 gives leaders read-only roster access. E03's main button "Request
  a change" assumes the leader wanted to move themselves. S03 has no rows for Announcements, Change requests,
  Check-in or Send update.
- **Fix:** One leader menu: My assignment, Briefing, Maps, Roster (read only), Factions & units (view only), Radio
  plan. E03 names the page ("Roster editing is for organizers. You can view the roster") and offers "View
  roster". Complete the S03 matrix.

---

## 3. Minor

1. **Design notes in product copy (G03, G05, G07, S02, A04, H03, E03).** "(open question for the Tracking API)",
   "needs a gate-scan record in the Tracking API: open question", "(open question: confirm this rule)", "Billing
   is not designed yet … open questions for Hex", "Only if the server turns confirmation on", "Here: allowed."
   Build agents copy board text. Move notes outside the frames or mark them `[spec]`.
2. **X01 implies a save queue.** "Save draft waits until the connection is back; keep this tab open" reads as an
   offline queue, which Planning does not have. Say "Save draft is off until you reconnect. Your text stays on
   this page while the tab is open." Also say what MP2's autosave ("SAVED 10:42") does offline.
3. **Promises nobody has made (M01, M02, S02).** "30 days' notice", "published events stay free until they end",
   "Planning and Tracking are free", "Max tested: 800" (no load test exists), "One click creates the game" (it is
   two games). Remove or mark until Hex decides Q9.
4. **Terminology collisions.** "Team" = a player's club (CSV), a side (O02 "2 teams"), and the event staff (S03
   "Team and permissions"). "Role" = command role (R01, S03) and loadout class (P07). "BLUFOR" = the product and a
   side (C02 Side select; R05 "Switch to BLUFOR side?"; Red Cell players use "BLUFOR Tracking"). Use "club",
   "side", "event staff", "loadout class".
5. **Jargon for casual players.** INDFOR, force-on-target (C02), TAK (M01), MCP (S01), "credit" (MP1), "Admin
   type" (MP2, G06), "HTTP 403" (G04), "error 503" (O05). Keep the error id; drop the status code from the
   sentence.
6. **P05/P06 checklist items Planning cannot see.** "Map downloaded in Tracking" can never tick (G03 says Planning
   cannot see it). "Get BLUFOR Tracking and sign in" cannot be known before a game exists. Make them self-check
   ("I did this") or remove them until Q7.
7. **G05 small gaps.** No sidebar entry (only a breadcrumb under Overview). "Call" with no player phone collected
   anywhere (C03, P01). Unit column omits the side ("1st Plt · 1-2"). RANGER is in 1-2 in G05 but still "placed"
   in G06's pending list: say whether G05 shows Planning or Tracking data.
8. **CM1 recipient line contradicts itself.** "312 players · 298 by email · 14 have no account yet (email only)".
   Should be "312 by email · 298 also see it on their event page".
9. **CM1 "Who bounced? Fix their emails on the roster".** For players with accounts the roster email is their login;
   the organizer cannot change it. Say "Ask them to update their account email" for account holders.
10. **R01 page size of 10.** 32 pages for 312 players, 50+ for the 500-person case. Use 50 rows with a sticky
    header, or virtual scroll.
11. **R04 re-import overwrites player edits.** 15 "updates" can replace callsigns and clubs players set themselves.
    Show the diff and default to "keep the player's value". "Import 316 players" counts 15 updates; say "Add 301,
    update 15".
12. **C03 lets the organizer untick Callsign.** Tracking needs a callsign. Lock it on. C03 has no field for the
    waiver link or file that E04 shows as "waiver.pdf".
13. **C05 (mobile) drops fields.** No organizer contact, no Save draft, no Cancel, no map preview.
14. **O03 (mobile) drops "I play in".** The phone home for a player is undrawn. E02 has two navs (tab strip and
    menu) and a "Review go-live" button that leads to the undrawn mobile go-live.
15. **Returning Tracking user cannot bring a roster in (O02).** "Those games stay in Tracking." Add "Start from a
    Tracking game: copy units and players" (reads `GET /events/{id}/roster` and `/units`).
16. **G07's Tracking header does not exist.** Tracking web's header is Events and Settings only, no product
    switcher, no Docs (`apps/web/src/pages/EventLayout.tsx:31-33`). Mark G07/G08 as Tracking work items, with an
    owner.
17. **Map editor parity (MP1, MP2, G09).** MP1 shows a grid, MP2 has no grid control. G09 sends zones, MP2 has no
    zone tool. MP2 has a text tool with no Tracking counterpart. MP2 types (Spawn, Admin) are not Tracking types.
18. **Small adjacent text-link pairs.** "Resend link · No-show" (G05), "Change · Remove" (S03) are under 24×24 px
    each (WCAG 2.5.8). Use an overflow menu or buttons.
19. **H01 is mouse-only.** Drag and Ctrl/⌘-click. Add a keyboard path (Space to pick, arrows, Enter to drop) or a
    per-row "Move to…" menu like H02.
20. **No stress cases.** No long event, faction or callsign names (Tracking allows 32-character callsigns and
    64-character unit names), no 360 px boards. Watch C05's date plus time row, H01 faction tabs and R01's
    callsign column.
21. **Missing empty states.** Briefing with no sections, Maps with no AO, Change requests with none waiting,
    Announcements with none sent, Check-in before the gate opens.
22. **CM2 export.** JSON helps nobody program a radio. Offer CHIRP CSV (what Baofeng owners use) and a printable
    card.

## 4. Nits

1. DS1 says Planning "adds 4 things"; the board and README list 5.
2. DS1 labels the light set "print and daylight; optional theme"; README says print only.
3. H01: the drag ghost covers the drop label ("Drop to add to 1-2 Dagge").
4. C04 "Finish and open the event" reads like "open sign-up". Use "Save and go to the event".
5. C06 does not ask for the new dates.
6. R05 emails "the 1-2 squad leader"; G06 says "both squad leaders are told".
7. P05 "Ask to change squad or side" vs P06 "Ask to change squad".
8. P04 promises "Before Dec 10 the organizer puts you in a squad"; the organizer set no such date.
9. O05 links a "Status page" that does not exist.
10. The bell (every header) and "Help" have no boards.
11. B04 says "page 1 of 2" with half the page empty; show what goes on page 2.
12. E04 "Edit caps" has no rule for a cap below the current count.

---

## 5. Claims about Tracking: checked against the code

| # | Claim (board) | Verdict | Evidence |
|---|---|---|---|
| 1 | Tracking has no faction level; units are Platoon \| Squad (README, G01, G09) | TRUE | `S/Hierarchy.cs:34` `enum UnitKind { Platoon = 0, Squad = 1 }`; `S/Domain.cs:22` "V1 is single-faction" |
| 2 | A side cannot be hidden inside one game, so one game per faction (C02, G09) | TRUE | Visibility is per rank, not per side: `S/VisibilityCore.cs:24-36`; FactionLeader and Marshal see the whole game `:48,52`. POI affiliation only colors the ring (`S/Gameplan.cs:72`) |
| 3 | Briefing sections become **pinned** orders; map reminder pinned first (G01, G02, G04, G07, G08) | FALSE | Order routes: create, list, ack, acks, retract only (`S/GameplanEndpoints.cs:63,129,163,200,223`). No "pinned" anywhere in the server |
| 4 | A briefing edit "updates the pinned order" (G06) | FALSE | No order update route (same lines); only retract `:223` |
| 5 | Radio plan becomes "the Comms order"; sections keep formatting and audience (G01, G09, B01) | FALSE | Order body is plain text, max 1000 characters (`S/FieldCoordDb.cs:163`); audience is Faction/Platoon/Squad only (`S/Gameplan.cs:75`); no kind field |
| 6 | `PUT …/members/{w}/unit + role` (G09) | FALSE | Body is `AssignUnit(uint? UnitWireId)` only (`S/CommandEndpoints.cs:249`); a role changes only through roster import (`S/Program.cs:543-545`) |
| 7 | `POST /units` creates "units + leader roles" (G09) | PARTLY | `CreateUnit(Name, Kind, ParentUnitWireId)` (`S/CommandEndpoints.cs:248`); no leader on a unit; leader = member role (`S/VisibilityCore.cs:13`). No unit rename route |
| 8 | Roster with callsign, unit, role; players without an account join by email (G01, G09) | TRUE | Roster rows take email, callsign, unit, role (`S/Program.cs:1053`); UserId null until sign-up (`S/Domain.cs:135-140`); blank unit allowed (`S/Program.cs:458`) |
| 9 | Invite link works "until the game ends" (G01, G03) | FALSE | Expires game start + 24 h (`S/JoinCodes.cs:117-131`); default 100 uses (`:115`), cap 300 (`:112,171-172`) |
| 10 | Gate QR "works 4 hours, renewable" (G01, G03) | TRUE, with a cap | 4 h default, 24 h max (`S/JoinCodes.cs:103,109`); **30 uses** default (`:111`); "renew" = new code, old one off |
| 11 | Path "Tracking → Game → Invite players → Gate QR" (G03) | TRUE (iOS) | `apps/ios/AirsoftField/Home/CreateGameFlowView.swift:470`; `GameDetailViews.swift:132,401` |
| 12 | Go-live fails with "Tracking could not load the tile URL (HTTP 403)" (G04) | FALSE | The server never fetches tiles; only the web editor probes (`apps/web/src/pages/BaseLayerPanel.tsx:57`) |
| 13 | Offline pack zoom 13–19 (MP1, MP2, G01, G02, G07) | FALSE above 18 | Event pack max zoom 18: `apps/android/app/src/main/kotlin/com/airsoft/field/map/OfflineTiles.kt:68`; iOS `apps/ios/Sources/FieldMapCore/OfflineTiles.swift` mirrors |
| 14 | "Over 500 MB, phones may refuse" (MP2) | FALSE | Tracking uses tile counts: warn 12,000, refuse 40,000, at 50 KiB per tile (`OfflineTiles.kt:55-62`) |
| 15 | Grid "MGRS 100 m" (MP1, G01) | PARTLY | Modes None/Simple/Military; Military is "MGRS-style … a basic pass" (`S/Domain.cs:112-114`) |
| 16 | POI type "Admin"; "Spawn / FOB" (MP2, G06) | FALSE | `IconType` has no Admin (`S/Gameplan.cs:56-66`); Spawn is a zone type (`S/Gameplan.cs:218`) |
| 17 | Game gets "Dec 12 07:00 – Dec 13 13:00" (G01) | FALSE for end and zone | Event has `StartsAt` only, no end, no time zone (`S/Domain.cs:35`) |
| 18 | "Joined Fri 19:04", "updated 1 min ago" (G03, G05) | PARTLY | Roster GET has `signedUp`, `checkedIn`, `keyIssuedAt`, `invitedAt`; no joined-at time (`S/Program.cs:925-926`) |
| 19 | Gate-scan record and "map downloaded" (G03, G05, Q7) | Correctly marked new | Not in the server. Note: Tracking's `checkedIn` already means "phone key registered" (`S/Program.cs:925`) |
| 20 | Account has a default callsign for both products (A02, P07, S01) | FALSE | `AppUser` has `DisplayName` only (`S/Domain.cs:10-14`); callsign is per membership, default `Player-XXXX` (`S/CallsignDefault.cs:17`) |
| 21 | Callsign "2–16 letters or numbers" (A02) | Does not match | Tracking: up to 32 Latin-1 characters, no `@` (`S/CallsignRules.cs:26-33`) |
| 22 | `/auth/enter` is one form; "Not you? Undo"; no magic link (A01, A02, Q4) | TRUE | `S/AuthEnter.cs:6-21`; undo window 10 min (`S/AccountDeleteEndpoints.cs:179,224-233`); only an email-confirm link (`S/EmailSender.cs:6`) |
| 23 | "Sign-in paused for 15 minutes after 5 wrong passwords" (A04) | FALSE | `lockoutOnFailure: true` (`S/AuthEnter.cs:70`) with no lockout options set anywhere, so Identity defaults apply: 5 tries, **5 minutes** |
| 24 | "Account deleted" notice; "events stay with your co-organizers" (A04, S01) | FALSE | `/auth/enter` has no deleted reason; the email simply makes a new account (`S/AuthEnter.cs:79-84`). Owned games go to the highest-ranking member, else are deleted (`S/EventDeletion.cs:18-40`; `S/AccountDeleteEndpoints.cs:190-193`) |
| 25 | "Where you are signed in" lists Tracking devices (S01) | FALSE | No session-list route; refresh tokens stored as hashes (`S/FieldCoordDb.cs:37-44`); `/auth/tokens` lists API tokens (`S/ApiTokens.cs:48-63`) |
| 26 | Tracking docs page "Download maps before you lose signal" (G02, README) | FALSE | Only onboarding copy: `apps/android/.../ui/home/OpeningScreens.kt:79`, `apps/ios/AirsoftField/Home/WelcomeSignInViews.swift:28`; docs site is external and has no such page in the repo |
| — | Tracking web header has a Planning \| Tracking switcher and Docs (G07) | Not built | Header is Events + Settings (`apps/web/src/pages/EventLayout.tsx:31-33`); tabs Overview…TAK match (`:48-54`); "SCHEDULED" badge is real (`:43`) |
| — | "Planning uses the Tracking web tokens unchanged", Inter + JetBrains Mono (DS1) | PARTLY | Tracking web `:root` has bg, panel, line, fg, muted, accent, err, ok only, no warn or ink; font is `system-ui` 15 px (`apps/web/src/styles.css:1-2`) |
| — | "Signing in on /plan also signs you in to Tracking web (same session)" (A01) | UNVERIFIED | Works only if both run on one origin (see Q1); no shared-session design exists |
| — | iOS back button reads "Games" (G08) | UNVERIFIED | Home hides its navigation bar (`apps/ios/AirsoftField/Home/HomeView.swift:55`), so the back label is probably "Back" |
| — | "Leaders can place them in the field" (G01) | UNVERIFIED | `PUT /members/{w}/unit` has no rank check in the handler (`S/CommandEndpoints.cs:85-107`); only the membership gate (`S/EventAccess.cs`). **Side note for Tracking:** any member may move any member. Check whether that is intended |
| — | Hidden rule: orders and points must be authored by the caller's own roster row | Not in the design | `S/GameplanEndpoints.cs:73,270`. Planning's go-live must act as a member of each game (see M1) |

---

## 6. The README's 15 open questions

### Obvious answers (no need to wait for Hex)

- **Q1 URL: use the path, `blufor.hexception.com/plan`.** A01 promises one session across both products. On one
  origin that is free. A subdomain needs shared cookies, CORS and token handoff.
- **Q2 Repo name: rename the GitHub repo to `blufor-planning`, keep the Azure resource names.** GitHub redirects
  renamed repos. Azure resources cannot be renamed in place, and users never see their names.
- **Q4 Magic link: drop it.** Tracking has none (`S/EmailSender.cs:6` is email confirm only). Adding it means new
  auth in three clients. Players arrive by sign-up link with a password anyway. Record the change to
  REQUIREMENTS §9.
- **Q5 Roster owner after go-live: as drawn, plus a conflict view.** It follows the design's own rule ("nothing
  moves under a player in the field without the organizer choosing"). Field moves win until the organizer
  chooses. G06 must show them (M4).
- **Q6 Map editor: reuse Tracking web's editor, never build a second one.** `apps/web` already has boundary, grid,
  zones, points, routes and base layer with zoom inputs (`Editor.tsx`, `BaseLayerPanel.tsx:220`). Extract it to a
  shared package with a storage adapter. REQUIREMENTS §12 "interactive mapping out of scope" is overtaken by
  Hex's family decision; note it.
- **Q7 Tracking API additions: yes, and the list is longer.** Engineering work, not a product call. Add: order pin,
  edit, Markdown and leaders audience (B1); join-code uses above 300 (B2); event end time and time zone (M5);
  `defaultCallsign` on the account (M12); session list (claim 25); joined-at time (claim 18); unit rename (M4);
  role in the unit call (claim 6); gate scan; map downloaded; planning link.
- **Q8 Public sign-up: keep both, as drawn.** Sign-up link and CSV joined by email. Payment stays on the ticket
  site in v1. Record the change to REQUIREMENTS §11.
- **Q10 Light theme: stay dark; light for print only.** One design system with Tracking. Fix DS1's "optional
  theme" label.
- **Q11 OPFOR visibility: hidden by default, organizer may allow.** Milsim norm, and it matches the reason for one
  game per faction. Apply it to points, nets and files too (B4).
- **Q14 Radio bands: legal channel lists by region, not "136–174 MHz".** US default FRS/GMRS and MURS channels; EU
  PMR446; licensed bands opt-in only (M17).
- **Q15 Stale PRs: close the UI PRs with a link to this design; salvage server logic only.** The UI they touch is
  replaced. Keep the frequency audit log and EventOwner server code if it passes review.

### Need Hex

- **Q3 One game per faction, or a faction level in Tracking.** The code supports one game per faction today
  (claim 2). A faction level is a large Tracking change (visibility, maps, orders, TAK). Recommend one game per
  faction for v1, plus a marshal game switcher (M1). Hex decides whether "one map with both sides" is a v2 goal.
- **Q9 Billing.** Plans, prices, who pays. Until then remove the promises (Minor 3).
- **Q12 Loadout and chrono.** Scope call. Recommend deferring: P07 has no organizer side, and chrono happens at the
  gate, which is Tracking's offline domain.
- **Q13 Briefing display channel.** Whether it is wanted is Hex's call. If yes, it is a game-day screen at the
  field, so by Hex's online/offline rule it belongs in Tracking.
- **New: REQUIREMENTS §8 offline files (M15).** Send files to Tracking, or change the requirement.
