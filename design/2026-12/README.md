# BLUFOR Planning — screen set (2026-12, built for the faction leader)

Rally Point Zero (RP0, this repo) is revived as **BLUFOR Planning**, the pre-event planning website of the BLUFOR
family. The live field app (erichexter/airsoft-app) is **BLUFOR Tracking**. Both use one BLUFOR account, one design
system and one header with a product switcher (Planning · Tracking).

**Who plans (Hex, 2026-12-05):** "the bigger events, the planning is on the faction leader and independent of the
sales. the smaller events are ones where a single person organizes it." And: "the plan my side is the primary use case.
it's easier for a faction leader to pick a system then convert a whole event." And: "the whole event works for a small
field doing a multi hour event once a year."

Two personas:

- **Path A, primary: the faction leader.** Leads one side at someone else's event and picks BLUFOR for that side alone.
  The promoter and OPFOR may never use BLUFOR; OPFOR is just a name.
- **Path B, secondary: the small-field organizer.** A local field's owner or staffer running one multi-hour special
  event a year (one day, 40–150 players). Copies last year's event, assigns two sides, checks people in at the gate.

**Where faction leaders' people are (Hex, 2026-12-05):** "in most my experience planning is in facebook groups and
group messaging" and "most of the purchasing stuff produces some sort of Excel or CSV." So the design leads with the
ticket export and Facebook, and Discord is one option among several.

**Path A in practice.** Sign in, "Plan my side", type the event's name, dates and field, name your side, then bring
your people. Best: **upload the ticket export** (.xlsx, .xls or .csv) from the promoter or your own sales; columns are
matched (order, buyer vs attendee, ticket type, team/side), a side filter keeps Raven's rows ("Team = BLUFOR": 164 of
300), one buyer with 3 tickets becomes 3 players, and payment columns are ignored and never stored (C03). Or **paste
names** copied from a Facebook event's Going list, a group post or a group chat (Messenger, iMessage, GroupMe, WhatsApp,
SMS); profile noise like "Going · 2 mutual friends" is stripped (C03c). Then Google Form, then Discord. Names with no
email become places to claim ("names now, emails later", C03b). You land in the workspace with a recruiting link ready,
in about two minutes, with share buttons for your Facebook group and group text first and the link preview Facebook and
Messenger show (C04, E04). Players mostly open it in Facebook's or Messenger's in-app browser; the join pages work
there (P02, P02a, P02b, P04), and "open in Safari or Chrome" appears only to save a file (MP3). Nothing is emailed until BARON chooses. Then
units, OPORD/SOP, your map, radio nets, and Send to Tracking for your side only, plus updates after the send.
Every email is confirmed by Planning before it can claim a place or a role (P02b, A05). People on BARON's imported list
get in at once; other link joins wait for approval and see nothing of the plan until then.
Nothing requires, assumes or nags about a promoter or OPFOR. The one growth hook is a soft, unticked
"Invite the OPFOR leader to plan with BLUFOR too" on C02; it never blocks anything, and plans stay private either way.

**Path B in practice.** The two sides are BLUFOR (blue/teal) and OPFOR (orange). "Copy last year's event" is the main start: the field's map and rules are saved with the field;
sides, the one-page briefing and the questions are copied (K00, K01). Two sides, assigned by the organizer or
auto-balanced (friends kept together), a single-level squad list, radio optional. Tracking is optional for players at a
four-hour local game. The gate (check-in and walk-ups) runs in BLUFOR Tracking on the staffer's phone, because Tracking
works offline and the gate is where signal is worst; Planning is online only (K04). The waiver is a link to the field's
own waiver: BLUFOR records no acceptance. It reuses the same faction tools and is built after path A's beta. A promoter
listing for big events is a later, optional extra.

Story on every path A board: **BARON** (Chris Tan) leads **Task Force Raven** at OP: KESTREL RIDGE, Sat Dec 12 – Sun Dec 13,
at Kestrel Ranch. BARON typed the event in; nobody else uses BLUFOR. Co-leader ATLAS (Jo Park); 1st Platoon leader KNOX.
The opponent is **OPFOR**, only a name. Raven is shown as the BLUFOR side ("Task Force Raven · BLUFOR"); where a
sentence also names a product, it reads "Raven (BLUFOR)" vs "BLUFOR Tracking". Path B story: **Dee Marsh** at **Cedar Hill Airsoft** runs Winter Op 2027
(Sat Jan 16, 10:00–15:00, 120 places), copied from Winter Op 2026.

- **Penpot:** file "BLUFOR Planning — screens (2026-12)", project "Ares Clone (agent)":
  http://wolf-prime.tailc17728.ts.net:9001/#/workspace?team-id=34592f18-f2b7-8065-8008-c815378179a7&file-id=26b79641-8324-808b-8009-0c6c50bbc43e
  Eleven pages, 80 boards.
- **Exports:** [boards/](boards/), one PNG per board at 1x.
- **Build plan:** [BUILD-PLAN.md](BUILD-PLAN.md). **Reviews:** [ADVERSARIAL-REVIEW.md](ADVERSARIAL-REVIEW.md) (round 1)
  and [ADVERSARIAL-REVIEW-2.md](ADVERSARIAL-REVIEW-2.md) (round 2; section 8 below answers it finding by finding).
- **Current app reference:** [current-app/](current-app/).
- **Source:** [src/](src/). `lib.js` is the BLUFOR 1.0.2 kit copied verbatim; `lib26.js` adds the Planning widgets and
  the one sample fixture (`SIDE`, `PLAYERS`/`RAVEN`, `BRIEF`, `NETS_RAVEN`, `TIMES`, `PACK`). With the Penpot MCP
  pipeline up (`PENPOT_PROJ=34592f18-f2b7-8065-8008-c81959830a4c scripts/penpot-mcp-connect.sh 26b79641-8324-808b-8009-0c6c50bbc43e`):
  `python3 src/run.py bx src/e01.js` rebuilds and exports one board. `run.py` refuses to run on any other Penpot file.

## 1. Decisions applied (Hex defaults, 2026-12-05; Hex can overturn them)

| # | Decision |
|---|---|
| Q1 | Planning lives at the path `blufor.hexception.com/plan`: same origin as Tracking web, one session. |
| Q2 | The repo is renamed later; copy is unchanged. |
| Q3 | One Tracking game per side. **Path A:** the faction leader creates and owns their side's game; faction staff are FactionLeader in it; nobody else is added. **Path B:** the organizer owns both sides' games and switches with Tracking's game switcher (G10). |
| Q4 | No magic link (Tracking has none). REQUIREMENTS §9 to be updated. |
| Q5 | Field moves made in Tracking win until the faction leader or a co-leader chooses; Send update shows the conflict (G06). A role change is sent with Tracking's current unit and callsign, so it never undoes a field move. |
| Q6 | Planning embeds Tracking web's existing map editor (shared package, Planning storage adapter). No second editor. |
| Q8 | **Path A:** players join a side through the faction leader's link, or come from the leader's own list (ticket export in Excel or CSV, pasted names from Facebook or a group chat, Google Form, Discord), joined by email; names with no email become places to claim. No tickets; cap and waitlist belong to the side. **Path B:** one event sign-up page; the field assigns sides, players only name who they play with. Payment always stays outside BLUFOR. |
| Q9 | Billing undecided. Boards show only "Free during beta". |
| Q10 | The app is dark only. Light theme exists only for the A4 print briefing. |
| Q11 | **Path A:** the plan is private to the side's staff; OPFOR is only a name and never sees anything. **Path B:** players see only their own side; the organizer holds both. |
| Q12 | Loadout and chrono are deferred. |
| Q13 | Planning is online only. Offline briefing, radio nets and files reach players through a proposed Tracking **Event briefing**, one per side's game. NEW TRACKING WORK. |
| Q14 | Radio channels are legal lists by region: US FRS/GMRS/MURS (GMRS needs a license), EU PMR446. The leader can mark the event's own marshal net (MURS 1) so Raven avoids it. Radio is optional in path B. |
| Q15 | Close the stale UI PRs with a link to this design; salvage server logic only if it passes review. |
| Q16 | **Plan my side is the product.** Landing (M01) and first run (O02) sell "Run your side like a unit"; the whole-event path is a quiet "Running the whole event?" link. Path B and the promoter listing are built after the beta. |
| Q17 | **Getting started takes minutes and import is first-class** (C01–C04, C03b): event, side, your people (paste or upload), done with a live link. Path B starts from "Copy last year's event" (K01). |
| Q18 | **Email ownership (review 2 B2).** Planning confirms every email with a 6-digit code before it can claim a pasted row, a link join or a co-leader invite. Roles go to Tracking only for confirmed emails; unconfirmed players are sent with no role. Tracking's `REQUIRE_CONFIRMED_EMAIL` is off in prod and is not relied on. |
| Q19 | **M1 is a complete path A** including updates after the send, withdraw, radio nets, change requests and announcements; it grows by about 2 weeks. Every M1 board links only to M1 screens. |
| Q20 | **Link joins:** people on the imported list get in directly; anyone else who joins by link waits for approval (on by default; the leader can turn it off) and sees nothing of the plan until approved. One duplicate-callsign rule everywhere: imported, marked, fixed before the send. |
| Q21 | **Co-leaders** can do the first send and scheduled sends with their own account. A co-leader can ask to take over; with no answer from the owner in 72 hours, they become owner and the scheduled send moves to them. |
| Q22 | **Path B:** Tracking is optional for players; the gate runs in Tracking on the staffer's phone and works offline (T4); the waiver is a link only, with no recorded acceptance and no under-18 handling. |
| Q23 | **Returning Tracking users** can send into a Tracking game they already own (owner only), with a roster merge preview, instead of getting a second game (G01). |
| Q24 | **Map files and links: everyone, or leaders only** (#1248, M7). Every player on the side sees a file or link, unless staff mark it "Leaders only". Leaders only means squad leaders and up, the same line as leaders-only points and zones. A plain player gets 404 for a leaders-only file. MP1's "Hide" and "in Tracking" are not built. The player page does not promise offline files in Tracking, because the send never reads them. |

## 2. Product boundary

| | BLUFOR Planning | BLUFOR Tracking |
|---|---|---|
| When | Weeks before the event, up to sending to Tracking | Game day, and the evening before to sign in and download |
| Where | Web only (desktop first, solid mobile web) | iPhone, Android, web |
| Network | **Online only.** Offline banner, unsaved-change protection (X01). No offline mode. | **Works offline.** Map pack, roster, orders, proposed Event briefing. |
| Owns | Faction plans: recruiting, roster, imports, change requests, units, briefing, map, files, radio nets, announcements, faction staff. Later: a field's annual event (path B). | Sessions, live map, orders, reports, TAK, join codes, gate QR |
| Not here | Tickets, payment, the event's waiver and gate (path A) | — |

**Words.** "Send to Tracking" for the handoff. Before game start: **In Tracking · Sat 09:00** (Tracking state Scheduled).
"Live in Tracking" only when Tracking says Active. After sending, the sidebar item is "Tracking".

**The handoff for one side (G01–G09).** The faction leader or a co-leader sends the side's game; the sender becomes
its owner. In sending order (players get our email only after every part arrived):

1. One game for the side (`POST /events`), or a game the sender already owns (Q23). Tracking makes the caller owner and
   FactionLeader (Program.cs:251-310). Start time from the event facts. Retry on 500 (concurrent `WireId`, rule 9).
2. Co-leaders as FactionLeader rows, **only for confirmed emails** (Q18).
3. Units, then roster: callsign, unit, role. Unit labels ≤ 32 characters or the whole import fails (FieldCoordDb.cs:100);
   G01 checks every limit. Players with unconfirmed emails go in with no role. Places nobody claimed are not sent.
4. Map: the AO the leader drew on Satellite (the PDF trace layer stays in Planning), grid, base layer, and the side's
   points and zones for everyone, a platoon or a squad. "Leaders" points stay in Planning (Tracking has no such audience).
5. The side's Event briefing (NEW TRACKING WORK). Co-leaders-only sections are never sent.
6. First order: "Download the event map before you drive out". Apps poll for it; nothing is pushed.
7. Planning's own email to each confirmed player: App Store and Google Play links, how to sign in with that email, a
   per-player resend. Tracking's invite call (`POST …/invites`) is not used to reach players: it sends once per member,
   cannot resend, depends on `RESEND_API_KEY` and links to `APP_INVITE_URL`. One `kind:"invite"` join code for walk-ups:
   `maxUses` = roster + 10% (cap 300), until start + 24 h. Code joiners pick a callsign in the app and get no unit.

Before any retry the send job reads back from Tracking and matches units, points and zones by name, because those routes
have no idempotency key. One leader can send at a time (G06 lock).

After the send (G06): moves, role changes (re-sent with Tracking's current unit and callsign), removals (`revoke`), a
moved start time (`PUT /events/{id}`, codes move with it), briefing versions, AO and point changes ("download again").

Path B runs steps 1–7 once per side with the organizer as owner, and the gate runs in Tracking (K04, T4).

**Map pack (B3, M6, review 2 Minor 21).** Satellite is the default base layer. Tracking's basemap pack stops at zoom 16,
so the slider is 13–16 for Satellite; only an owner's own tile URL ("Event map") goes to 18. Tile test at the AO center
at the lowest and highest zoom when the base layer is saved and again in G01. Pack size: tiles × 50 KiB; Tracking warns
above 12,000 tiles and, above 40,000, the apps drop the top zoom level. Sample AO ≈ 30 tiles, about 1.5 MB.

## 3. Handoff calls: verified, partly, or NEW

Evidence: erichexter/airsoft-app `services/FieldCoord.Api/` at `ce2853d`. G09 shows the same 21 rows.

| # | Planning | In the side's Tracking game | Call · evidence | Status |
|---|---|---|---|---|
| 1 | Faction plan (one side) | One game; sender = owner + FactionLeader | `POST /events` · Program.cs:251-310; retry on 500 (WireId race) | Verified |
| 2 | End time, time zone | — | `StartsAt` only · Domain.cs:35 | **NEW** (T2) |
| 3 | Co-leaders | FactionLeader rows, confirmed emails only | roster role column · Program.cs:491; an email row is claimed by whoever registers it first · Program.cs:371-375 | Partly |
| 4 | Platoons, squads | Units (Platoon \| Squad) | `POST …/units` · CommandEndpoints.cs:21; no idempotency key | Partly |
| 5 | Roster: callsign, unit, role | Members | `POST …/roster` · Program.cs:419; callsign required, no uniqueness or Latin-1 check on import, unit label ≤ 32 (FieldCoordDb.cs:100) | Partly |
| 6 | AO, grid, base layer | Boundary, grid, https XYZ basemap with attestation | AoConfigEndpoints.cs:29,31,38,157-173 | Verified |
| 7 | Points, zones | Faction, platoon or squad audience | GameplanEndpoints.cs:24,357-395; ZoneEndpoints.cs:38; no "leaders" audience, no idempotency; POI create is NeedsCommand (EventAccess.cs:154) | Partly |
| 8 | Briefing sections, nets, files | Event briefing | none: orders are plain text ≤ 1000 (FieldCoordDb.cs:163) | **NEW** (T1) |
| 9 | Download reminder | First order; apps poll, no push | `POST …/orders` · GameplanEndpoints.cs:63-125 | Verified |
| 10 | Player email | Planning's own email; Tracking invite only marks rows | `POST …/invites` · Program.cs:576-613: once per member, no resend, needs `RESEND_API_KEY`, `APP_INVITE_URL` default is a tailnet URL (:583) | Partly |
| 11 | Walk-ups | `kind:"invite"` code: roster + 10%, ≤ 300, start + 24 h | JoinCodes.cs:103-132,328; default "gate" kind is 4 h / 30 uses; no unit, blank callsign (:865) | Partly |
| 12 | Move a player after sending | Member unit | `PUT …/members/{w}/unit` · CommandEndpoints.cs:85; gate EventAccess.cs:73-125 (entry :85) | Verified |
| 13 | Role change after sending | Member role, current unit and callsign kept | roster re-import overwrites unit and callsign · Program.cs:516-518; Planning reads the roster first | Partly |
| 14 | Remove a player after sending | Member revoked | `POST …/members/{w}/revoke` · Program.cs:749 | Verified |
| 15 | Start moved | Game rescheduled; live codes move | `PUT /events/{id}` · EventLifecycleEndpoints.cs:61-72 | Verified |
| 16 | Unit rename | — | no unit update route · CommandEndpoints.cs:21,54 | **NEW** (T5) |
| 17 | Game-day view (G05) | Checked in, from game day only | `GET …/roster` · Program.cs:563,925; `UserId` bound only at check-in (:665-672) or code join (JoinCodes.cs:850) | Partly |
| 18 | Link back to the plan | — | none | **NEW** (T3) |
| 19 | Withdraw | Game ended; cannot be undone; any FactionLeader can | `POST /events/{id}/end` · EventLifecycleEndpoints.cs:96,121; EventAccess.cs:79 | Verified |
| 20 | Scheduled sends | Sender's personal API token, write | ApiTokens.cs:124-149,186: no expiry, 50 per user, create and revoke need a session | Partly |
| 21 | Send into a game you own | That game, owner only | `GET /events/mine` | Verified |

## 4. Tracking API additions, in the order one side needs them (review 2 §7)

| Order | # | Addition | Why, for one faction leader |
|---|---|---|---|
| 1 | T0 | **Who am I, fixed:** `GET /me` outside `/auth` (API tokens get 403 under `/auth`, ApiTokens.cs:186), loopback calls exempt from the per-IP limiter, returns `userId` and `email` only (`DisplayName` is never set; Planning keeps the name). | One session. Needed from day one. |
| 2 | T1 | Event briefing: server first, iOS/Android 1.0.4 submitted mid-M1 | The only addition that blocks the handoff. App review is the critical path, so it goes before T9. |
| 3 | T9 | Shared map editor package | Until it lands, MP2 embeds Tracking's editor against a Planning adapter or a draft game. |
| 4 | T5 | Unit rename | One route, no migration; G06 stops greying out renames. |
| 5 | T11 (new, optional) | `PUT …/members/{w}/role` | Replaces the read-then-resend workaround for role changes (Q5). |
| 6 | T7, T3, T2, T8, T10 | Help page, Planning link, end time and zone, family tokens, product switcher | Wanted, not blocking. |
| Path B | T4 | Gate record and walk-up add, offline | The home of the path B gate (K04). |
| Path B | T6 | Switcher grouping | The field organizer owns both side games (G10). |

Not needed now: binding `UserId` before check-in (G03/G05 show only what Tracking reports), a Tracking invite resend
(Planning sends its own email), a faction level, event staff in every game. Before the beta check prod
`APP_INVITE_URL` and `RESEND_API_KEY`; turning on `REQUIRE_CONFIRMED_EMAIL` stays Hex's call after 1.0.4 (Q18).

## 5. Boards

Requirement references are to [REQUIREMENTS.md](../../REQUIREMENTS.md). Path A unless the board name says Path B.

### 00 · Cover, 01 · System
| Board | What it shows |
|---|---|
| CV Cover | Built for one faction leader; page index (11 pages) |
| DS1 Tokens | WCAG AA fixes; BLUFOR (Raven) teal, OPFOR orange; light set for print only |
| DS2 Components | Header (My plans · Help), faction sidebar, chips, table, squad card, 3-step wizard, tabs, NEW tag |
| DS3 RP0 → BLUFOR | Kept, changed, dropped |

### 02 · Family site + account
| Board | What it shows |
|---|---|
| M01 / M02 Family landing | "Run your side like a unit"; "Plan my side, free"; quiet "Running the whole event? For small fields" link |
| A01–A04 | One sign-in form, new account, errors (join link kept) |
| A05 Co-leader invite | ATLAS confirms her email with a code, then accepts; what a co-leader can do (send, take over) |

### 03 · Home + start a plan
| Board | What it shows |
|---|---|
| O01 / O03 My plans | Sides I lead, sides I help plan (co-leader), I play in; quiet "Run your field's annual event" link |
| O02 First run | One big "Plan my side" card; joining a side; path B link |
| O04 / O05 | Loading, could not load |
| C01 Plan my side 1 of 3 | Event name, start, end, optional gate time, field (time zone from the field), optional event site; link to copy a past plan |
| C02 Plan my side 2 of 3 | Side name, color, cap, optional co-leaders; OPFOR as a name (optional color and size); soft unticked "Invite the OPFOR leader" |
| C03 Plan my side 3 of 3 | Ticket export first (.xlsx/.xls/.csv): kestrel-ridge-tickets.xlsx, 300 rows, side filter Team = BLUFOR → 164, one buyer with 3 tickets → 3 players, payment columns ignored; 147 with email, 17 places to claim; "Email them now" unticked |
| C03c Paste names | A Facebook event "Going" list pasted with its noise; 222 lines → 64 names |
| C03b Places to claim | Names only (from Facebook, a group text or post): names now, emails later; claim links; name claims wait for approval |
| C04 Raven is ready | Live Raven link, import result, next steps: email the 141, send 17 claim links, fix 2 callsigns |
| C05 (390) | Step 1 on a phone |
| C06 Copy from a past plan | Units, SOP, nets, questions; or the map from a Tracking game you own; players never copy |

### 04 · Faction workspace
| Board | What it shows |
|---|---|
| E01 / E02 Faction overview | Event facts you typed in; Raven 164/200; readiness for Raven's send |
| E03 No access | Unit leader opens roster editing |
| E04 Recruiting | Raven link, paste or import, cap and waitlist, approval of link joins not on your list (on), email last time's players |
| R01–R06 | Roster with email-confirmed state and "joined by link" filter, empty (paste first), CSV re-import (40 rows, one callsign rule), change requests, phone |
| H01–H03 | Units builder, tap to move, view only (unit leader) |

### 05 · Briefing, maps, comms
| Board | What it shows |
|---|---|
| B01–B04 | OPORD, comms, SOP, leaders' annex, field rules copied from the event's site; print |
| MP1 / MP2 | Raven's map on Satellite (zoom 13–16) with the event's PDF as a Planning-only trace layer (Planning work: PDF to tiles); point audiences: everyone, platoon, squad; "leaders" stays in Planning |
| MP3 | Player map view |
| CM1 | Email Raven, its leaders or staff |
| CM2 | Raven's nets; conflict inside Raven; the event's marshal net marked to avoid |

### 06 · Players
| Board | What it shows |
|---|---|
| P01 Join Raven (desktop) | The leader's link: no side picker, 10-character passwords, "joining both sides is not allowed" (BARON's rule), continue to confirm the email |
| P02 / P02a / P02b | Join on a phone, signed in / no account yet / confirm the email, then "in" (on the list) or "waiting" (sees nothing) |
| P03 / P03b | Raven full (Raven's waitlist), link closed, waiting for approval; waitlist states |
| P04 | You joined Raven; Raven opens in Tracking "when BARON sends it" |
| P05 / P06 / P08 | My assignment; ask to change squad; "playing for OPFOR instead? give up your place first" |

### 07 · Send to Tracking (handoff)
| Board | What it shows |
|---|---|
| G01 | Check (confirmed co-leader emails, Tracking limits), send into a new game or one you own, "the evening before (moves with the date)", what is not sent |
| G02 / G02b | Confirm; scheduled send on hold (tile test failed) |
| G03 / G04 | Raven in Tracking: only counts Tracking has before game day, invite-kind walk-up code, our email resend; one part failed (read back before retry) |
| G05 | Game day: checked in / not checked in (from game day only) |
| G06 | Send update to Raven's game (AO redrawn, briefing edit, role) |
| G07 / G08 / G11 | Tracking web, iOS game and Event briefing (proposed) |
| G09 | Handoff map: the same 21 rows as section 3 |
| G10 (Path B) | Small-field organizer switches between the BLUFOR and OPFOR games |

### 08 · Settings + states
| Board | What it shows |
|---|---|
| S01 Account | Owned plans go to faction staff on deletion |
| S02 | Free during beta |
| S03 Raven co-leaders and permissions | Owner, co-leader (sends with own account), unit leaders, player; 72-hour takeover; "in Tracking, co-leaders can end Raven's game" |
| S04 Danger zone | Withdraw Raven (end Raven's game), delete an empty plan |
| X01 / X02 | Offline + unsaved; empty states |

### 09 · Path B: small-field annual event (secondary, after the beta)
| Board | What it shows |
|---|---|
| K00 The field | Cedar Hill's map, rules, waiver link, field staff, transferable owner, past events |
| K01 Copy last year's event | The main start: field map and rules kept with the field; sides, briefing, questions copied; last year's players are emailed only when sign-up is published |
| K02 Event page | One level: two sides with auto-balance (friends together), single-level squads, one-page briefing, field map reused, radio optional, send both |
| K03 Sign-up page | One page; the field assigns sides; "Play with" instead of a side picker |
| K04 Gate (Tracking iOS) | Check-in by name and walk-ups on the staffer's phone, offline; players need no app (T4) |

### 10 · Later: promoter listing (optional)
| Board | What it shows |
|---|---|
| PR1 A promoter lists a big event | Not needed by path A. Kept as one board for later. |

**Facebook-first and ticket export (Hex, 2026-12-05):** C03 is now the ticket export, C03c (new) pastes names from a
Facebook Going list, C04 and E04 share to Facebook groups and group texts with a link preview, CM1 copies for Facebook,
player pages show the in-app browser. **Terminology (Hex, 2026-12-05):** "the opposing side is opfor." The opponent is OPFOR everywhere; path B sides are
BLUFOR and OPFOR.

**Review 2:** added P02b (confirm your email), C03b (places to claim), K00 (the field page); K04 moved
into Tracking; 64 existing boards changed (see section 8). Earlier rework: K01–K04 and PR1 added, PR2/PR3 removed.

## 6. Current app inventory

The deployed front end (https://green-forest-02e38090f.6.azurestaticapps.net) shows only sign-in pages without an
account (screenshots in [current-app/](current-app/)). No data was created.

| Route (web/src/main.tsx) | Exists today | Designed as |
|---|---|---|
| `/auth/*` | Card forms | A01–A04 |
| `/dashboard`, `/events` | Event list, create dialog, duplicate | O01–O05, C01–C06 |
| `/events/:id` | Summary cards, edit, commander controls | E01, E02, E04 |
| `/events/:id/player` | Countdown, assignment, change request | P05, P06, P08, B02, B03, MP3 |
| `/events/:id/briefing`, `/maps` | Sections, links and uploads | B01–B04, MP1–MP3 |
| `/events/:id/roster`, `/hierarchy`, `/roster/import`, `/change-requests` | Roster, builder, import, requests | R01–R06, H01–H03 |
| `/events/:id/notifications` | Email blast | CM1 |
| (EventFrequencies, unused) | Frequencies | CM2 |
| (not in the data model) | Faction plans with typed-in events, join links, paste import, a field's annual event | C01–C04, P01–P04, K01–K04 |

The old app's one-faction-per-event model with a commander is already close to path A: a faction plan is its root.

## 7. Review 1 response (still in force)

ADVERSARIAL-REVIEW.md findings were fixed in fd37f15 (B1–B4, M1–M19, minors, nits; see that commit's PR comment on
#969). Side leaks are now structural (one side per plan); staff on game day applies to path B only; gate check-in belongs
to the event (path A) or to the field in Tracking (path B, K04).

## 8. Review 2 response, finding by finding

ADVERSARIAL-REVIEW-2.md (ac0b6ee). **Fixed: 2/2 Blockers, 17/17 Majors, 21/26 Minors fully and 3 partly, 9/9 Nits,
9/9 false and 13/13 partly-true Tracking claims, the wrong line, and the 10 hidden rules.** Deferred: Minors 23 and 24,
and parts of 17, 25, 26 (listed below).

| Finding | What changed |
|---|---|
| B1 M1 not shippable | M1 now includes Send update (G06), withdraw after the send (S04), radio nets (CM2), change requests (R05, P08), announcements (CM1) and game day (G05); about 2 weeks more (BUILD-PLAN §6). Every M1 board links only to M1 screens. M01 sells only what M1 ships. |
| B2 email claimed by first registrant | Planning confirms every email with a code before it can claim a row, a join or a co-leader role (P02b, A05, A01, A03, P01, P02a, K03). Roles reach Tracking only for confirmed emails; unconfirmed players go with no role (G01, G09 row 3, R01, S03). |
| M1 messy paste | C03 showed a real Google Sheets paste (now replaced: C03 is the ticket export, C03c the Facebook paste). C03b: names-only Discord list, places to claim with claim links. Paste on R02, E04, X02. "Discord export" wording gone. |
| M2 import emails everyone | "Email them now" is unticked on C03 and R04; C04 offers it as a next step; R01 shows "Not emailed yet". |
| M3 two duplicate-callsign rules | One rule on C03, C04, R04, G01: imported, marked, later sign-up asked to pick another, send blocked until unique; Latin-1 checked (R04). |
| M4 anyone with the link joins | Approval of link joins not on the imported list is on by default (E04); pending people see nothing (P02b, P03); R01 "Joined by link" and "Waiting approval"; P01 "joining both sides is not allowed" (BARON's rule); B01 points objectives to the leaders' annex. |
| M5 no takeover | Co-leaders send with their own account (G01, A05, S03); 72-hour takeover moves ownership and the scheduled send (S03, S01); S03 says co-leaders can end Raven's game in Tracking. |
| M6 "signed in" counts | G03 shows only roster and emails before game day; G05 shows "checked in" from game day; G07 and G09 row 17 corrected. |
| M7 Tracking invite email | Planning sends its own email with store links and per-player resend (G01, G02, G03, G05); Tracking's invite is not used to reach players (README §2). |
| M8 role change overwrites moves | G06: read Tracking's roster, resend with the current unit and callsign; optional T11 role route. |
| M9 PDF field map | MP2 trace layer, Planning only, labelled PLANNING WORK (PDF to tiles); Satellite default; MP1, C04, M01 copy matches. |
| M10 leaders-only audiences | MP2 audiences are everyone/platoon/squad; "leaders" stays in Planning; B01 locks the Tracking toggle for co-leaders-only sections; G01 lists what is not sent. |
| M11 date moves | C01 optional gate time; "the evening before (moves with the date)" (G01, G02); P04, P05, MP3 say "when BARON sends Raven"; G06 "Start moved" row; G09 row 15. |
| M12 staff have no way back | O01 and O03 "Sides I help plan". |
| M13 returning Tracking user | G01 "Send into a Tracking game you own" with a merge preview; C06 copies the map from a Tracking game. |
| M14 path B gate | Gate moved into Tracking on the staffer's phone, offline (K04, T4); players need no app; walk-ups added to the roster first. |
| M15 field ownership, waiver | K00 field page (map, rules, waiver link, staff, transferable owner); waiver is a link only (K03, K00); K01 emails on publish. |
| M16 8-character passwords | 10 characters on A03, P01, P02a, K03. |
| M17 T0 | `GET /me` outside `/auth`, loopback exempt from the limiter, no `displayName` (README §4, BUILD-PLAN §3–4). |
| Minor 1–16, 18–22 | Fixed: organizer leftovers; internal labels; one name "co-leader"; Team; one fixture; G09 = README; email truth; gate time; C02 invite field; C06 entry points; Discord field; O04; A04 session (14 days); B01 rules editable; E02; H02 tappable platoons; retry read-back and send lock; label limits in G01; invite-kind codes; map pack z16; S04 "cannot be undone" and revoke row. |
| Minor 17 | Partly: drafts kept on the device, Publish/Send/Schedule off offline (X01). MP2 offline state deferred to M2. |
| Minor 23 | Deferred to M2: 360-px variants of P02a, P05, K04. |
| Minor 24 | Deferred to M2: H01 platoon picker, R01 sort. Planning batches its own email by 100 (BUILD-PLAN). |
| Minor 25 | Partly: "full" and "changed" text, print warn #9A6110. 24-px targets and the X01 scrim deferred to M2. |
| Minor 26 | Partly: players line, "the promoter and OPFOR don't need it", M1-only features. Screenshots on M01 deferred. |
| Nits 1–9 | Fixed: time zone from the field; reassurance only on C01 and P01; "2 to look at"; one skip on C03; CM1 chip; B04 footer; reminder at 20:00 the night before; "next time their app checks in"; Part 95 note on CM2. |
| Tracking claims (§6) | All 9 false and 13 partly-true claims corrected in README §2–4, G01–G09, A03/A04, S03, MP2; wrong line EventAccess.cs:44 → :73-125. |
| Hidden rules (§6) | Covered in README §2–3 and BUILD-PLAN: confirmation off (Q18), per-IP limits (T0), revoke for removals, never re-import the owner with a lower role, no idempotency (read back), DB caps (G01), API token limits, code issuer role cap (codes are minted by the owner), retry on 500, no member cap. |

## 9. Video story notes

**Path A (the main video, ~90 s).** BARON leads Task Force Raven at OP: KESTREL RIDGE; the promoter and OPFOR do not
use BLUFOR. (1) Landing: "Run your side like a unit" → Plan my side. (2) C01–C03: types the event, names Raven,
uploads the promoter's ticket export (Excel): 300 rows, filtered to 164 BLUFOR players. (3) C04: the Raven link is live; he shares it in his Facebook group and group text, and the preview card shows Raven. (3b) A player opens it in Messenger and joins without leaving the app. (4) E04 → H01:
players come in; he drags squads together. (5) B01 → MP2: writes the OPORD, draws the AO from the event's PDF map.
(6) G01 → G02: sends Raven to Tracking the evening before. (7) G08 on a phone: a player downloads the map and reads the
briefing offline. End card: "Your side. Your system. Nobody else has to switch."

**Path B (a short second video, ~45 s).** Dee runs Cedar Hill's Winter Op once a year. (1) K01: copy last year's
event, new date, email last year's players; upload the field's own ticket export. (2) K02: auto-balance two sides, friends together; publish the one-page
briefing. (3) K03: players sign up. (4) K04: game morning, check-in and walk-ups at the gate in Tracking, even with no signal. (5) G10: she switches
between BLUFOR and OPFOR in Tracking.

## 10. Open questions for Hex

The review's six decisions are applied with its defaults (Q18–Q23); overturn any of them. Still open:

1. Beta: which faction, at which real event? Path A needs one real faction leader (you, or one you know).
2. Turn on Tracking's `REQUIRE_CONFIRMED_EMAIL` after 1.0.4 ships, so Tracking-only sign-ups are confirmed too?
