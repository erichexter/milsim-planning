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
  The promoter and the other side may never use BLUFOR; the opponent is just a name.
- **Path B, secondary: the small-field organizer.** A local field's owner or staffer running one multi-hour special
  event a year (one day, 40–150 players). Copies last year's event, assigns two sides, checks people in at the gate.

**Path A in practice.** Sign in, "Plan my side", type the event's name, dates and field, name your side, paste your
Discord or Google Form sign-ups (or upload a CSV), and you are in your faction workspace with a recruiting link ready.
That takes about two minutes. Then units, OPORD/SOP, your map, radio nets, and Send to Tracking for your side only.
Nothing requires, assumes or nags about a promoter or the other side. The one growth hook is a soft, unticked
"Invite their leader to plan with BLUFOR too" on C02; it never blocks anything, and plans stay private either way.

**Path B in practice.** "Copy last year's event" is the main start: the field's map and rules are saved with the field;
sides, the one-page briefing and the questions are copied. Two sides, assigned by the organizer or auto-balanced
(friends kept together), a single-level squad list, radio optional, walk-ups and check-in at the gate. It reuses the
same faction tools and is built after path A's beta. A promoter listing for big events is a later, optional extra.

Story on every path A board: **BARON** (Chris Tan) leads **Task Force Raven** at OP: KESTREL RIDGE, Sat Dec 12 – Sun Dec 13,
at Kestrel Ranch. BARON typed the event in; nobody else uses BLUFOR. Co-leader ATLAS (Jo Park); 1st Platoon leader KNOX.
Red Cell is only the opponent's name. Path B story: **Dee Marsh** at **Cedar Hill Airsoft** runs Winter Op 2027
(Sat Jan 16, 10:00–15:00, 120 places), copied from Winter Op 2026.

- **Penpot:** file "BLUFOR Planning — screens (2026-12)", project "Ares Clone (agent)":
  http://wolf-prime.tailc17728.ts.net:9001/#/workspace?team-id=34592f18-f2b7-8065-8008-c815378179a7&file-id=26b79641-8324-808b-8009-0c6c50bbc43e
  Eleven pages, 76 boards.
- **Exports:** [boards/](boards/), one PNG per board at 1x.
- **Build plan:** [BUILD-PLAN.md](BUILD-PLAN.md). **Review:** [ADVERSARIAL-REVIEW.md](ADVERSARIAL-REVIEW.md) (first
  round; section 8 lists what the next independent review must check).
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
| Q5 | Field moves made in Tracking win until the faction leader (or staff) chooses; Send update shows the conflict (G06). |
| Q6 | Planning embeds Tracking web's existing map editor (shared package, Planning storage adapter). No second editor. |
| Q8 | **Path A:** players join a side through the faction leader's link, or come from the leader's own roster (pasted Discord or Google Form export, or CSV), joined by email. No tickets; cap and waitlist belong to the side. **Path B:** one event sign-up page; the field assigns sides, players only name who they play with. Payment always stays outside BLUFOR. |
| Q9 | Billing undecided. Boards show only "Free during beta". |
| Q10 | The app is dark only. Light theme exists only for the A4 print briefing. |
| Q11 | **Path A:** the plan is private to the side's staff; the other side is only a name and never sees anything. **Path B:** players see only their own side; the organizer holds both. |
| Q12 | Loadout and chrono are deferred. |
| Q13 | Planning is online only. Offline briefing, radio nets and files reach players through a proposed Tracking **Event briefing**, one per side's game. NEW TRACKING WORK. |
| Q14 | Radio channels are legal lists by region: US FRS/GMRS/MURS (GMRS needs a license), EU PMR446. The leader can mark the event's own marshal net (MURS 1) so Raven avoids it. Radio is optional in path B. |
| Q15 | Close the stale UI PRs with a link to this design; salvage server logic only if it passes review. |
| Q16 | **Plan my side is the product.** Landing (M01) and first run (O02) sell "Run your side like a unit"; the whole-event path is a quiet "Running the whole event?" link. Path B and the promoter listing are built after the beta. |
| Q17 | **Getting started takes minutes and import is first-class** (C01–C04): event, side, your people (paste or upload), done with a live link. Path B starts from "Copy last year's event" (K01). |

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

**The handoff for one side (G01–G09).** The faction leader sends their side's game, as its owner. In sending order
(players are told only after every part arrived):

1. One game for the side (`POST /events`). Tracking makes the caller the owner and FactionLeader
   (Program.cs:251-300, verified). Start time from the event facts the leader typed in.
2. Faction staff, if any, as FactionLeader (roster import, role column).
3. Units, then roster (callsign, unit, role).
4. Map: the AO the leader drew (from the event's field map), grid, base layer, the side's points and zones.
5. The side's Event briefing (NEW TRACKING WORK), including the field rules the leader copied in.
6. First order: "Download the event map before you drive out".
7. Invites: Tracking's invite email to every player on the side (no code needed) and one join code for walk-ups with
   `maxUses` = roster + 10% (cap 300; a bigger side gets one code per platoon). Codes expire at start + 24 h.

Path B runs the same steps once per side, with the organizer as owner of both games, and adds gate check-in (K04).

**Map pack (B3, M6).** Tile test at the AO center at zoom 13 and 18 when the base layer is saved and again in G01.
Pack size by Tracking's formula: tiles × 50 KiB, warn above 12,000 tiles, refuse above 40,000. Sample AO ≈ 260 tiles,
13 MB. If the AO or points change after players could have downloaded, Send update tells them to download again (G06).

## 3. Handoff calls: verified or NEW

Evidence: erichexter/airsoft-app `services/FieldCoord.Api/` at `ce2853d` (2026-12-04). G09 shows the same table.

| # | Planning | In the side's Tracking game | Call · evidence | Status |
|---|---|---|---|---|
| 1 | Faction plan (one side) | Game (Scheduled) with StartsAt; caller = owner + FactionLeader | `POST /events` · Program.cs:251 (any signed-in user; owner and FactionLeader enrollment in the same handler) | Verified |
| 2 | End time, time zone | — | Event has `StartsAt` only · Domain.cs:35 | **NEW TRACKING WORK** (T2) |
| 3 | Faction staff | FactionLeader members | `POST /events/{id}/roster` (role column) · Program.cs:419 | Verified |
| 4 | Platoons, squads | Units (Platoon \| Squad) | `POST /events/{id}/units` · CommandEndpoints.cs:21; `UnitKind` · Hierarchy.cs:34 | Verified |
| 5 | Roster: callsign, unit, role | Members | `POST /events/{id}/roster` · Program.cs:419 | Verified |
| 6 | AO, grid, base layer | Boundary, grid, basemap | `PUT …/boundary`, `/grid`, `/basemap` · AoConfigEndpoints.cs:29,31,38 | Verified |
| 7 | Points, zones | POIs, zones | `POST …/pois` · GameplanEndpoints.cs:24; `POST …/zones` · ZoneEndpoints.cs:38 | Verified |
| 8 | Briefing, radio nets, files | Event briefing | none: orders are plain text ≤ 1000 chars (FieldCoordDb.cs:163), no pin or edit | **NEW TRACKING WORK** (T1) |
| 9 | Download reminder | First order | `POST …/orders` · GameplanEndpoints.cs:63 | Verified |
| 10 | Players on the side | Invite email | `POST …/invites` · Program.cs:576 | Verified |
| 11 | Walk-ups | Join code, roster + 10%, ≤ 300 uses, expires start + 24 h | `POST …/join-codes` · JoinCodes.cs:328; limits JoinCodes.cs:111-131 | Verified |
| 12 | Move a player after sending | Member unit | `PUT …/members/{w}/unit` · CommandEndpoints.cs:85; admin-gated · EventAccess.cs:44 | Verified |
| 13 | Role change after sending | Member role | roster re-import · Program.cs:419 | Verified |
| 14 | Unit rename | — | no unit update route · CommandEndpoints.cs:21,54 | **NEW TRACKING WORK** (T5) |
| 15 | Game-day view (G05) | Signed in, phone ready | `GET …/roster` · Program.cs:563; fields · Program.cs:925 | Verified |
| 16 | Link back to the plan | — | none | **NEW TRACKING WORK** (T3) |
| 17 | Withdraw the side | End the side's game (never delete) | `POST /events/{id}/end` · EventLifecycleEndpoints.cs:121 | Verified |
| 18 | Scheduled send and retries | Leader's personal API token, scope write | `POST /auth/tokens` · ApiTokens.cs:124-145 | Verified |

## 4. Tracking API additions, in the order one side needs them

| Order | # | Addition | For one faction leader |
|---|---|---|---|
| 1 | T0 | `GET /auth/me` | One session for Planning and Tracking. Needed from day one. |
| 2 | T9 | Shared map editor package | The leader draws the AO and points in the editor Tracking uses. |
| 3 | T1 | Event briefing (server, then iOS/Android 1.0.4) | The OPORD, nets and files readable offline in the field. **The only addition that blocks the handoff.** |
| 4 | T7 | Help page "Download the map before you go" | Linked from the first order. |
| 5 | T3 | Planning link on the game | "Planned in BLUFOR Planning" banner and a way back (G07, G08). Wanted, not blocking. |
| 6 | T2 | End time and time zone | Start–end on the game card. Wanted, not blocking: without it they stay in Planning. |
| 7 | T8, T10 | Family tokens, product switcher in Tracking web | One family look. |
| 8 | T5 | Unit rename | Renames after sending (G06 greys them out until then). |
| Path B | T6 | Switcher grouping | The small-field organizer owns both side games (G10). After the beta. |
| Path B | T4 | Gate record, offline | Gate check-in without signal (K04). After the beta, only if wanted. |

Path A adds no other Tracking work: a faction leader creating and owning their own game is today's behavior. Not
needed: a faction level in Tracking, event staff in every game, a listing id (dropped with the promoter-first design).

## 5. Boards

Requirement references are to [REQUIREMENTS.md](../../REQUIREMENTS.md). Path A unless the board name says Path B.

### 00 · Cover, 01 · System
| Board | What it shows |
|---|---|
| CV Cover | Built for one faction leader; page index (11 pages) |
| DS1 Tokens | WCAG AA fixes; Raven teal, opponent orange; light set for print only |
| DS2 Components | Header (My plans · Help), faction sidebar, chips, table, squad card, 3-step wizard, tabs, NEW tag |
| DS3 RP0 → BLUFOR | Kept, changed, dropped |

### 02 · Family site + account
| Board | What it shows |
|---|---|
| M01 / M02 Family landing | "Run your side like a unit"; "Plan my side, free"; quiet "Running the whole event? For small fields" link |
| A01–A04 | One sign-in form, new account, errors (join link kept) |
| A05 Faction staff invite | BARON asks ATLAS to help plan Raven |

### 03 · Home + start a plan
| Board | What it shows |
|---|---|
| O01 / O03 My plans | Sides I lead, I play in; quiet path B link |
| O02 First run | One big "Plan my side" card; joining a side; path B link |
| O04 / O05 | Loading, could not load |
| C01 Plan my side 1 of 3 | Event name, dates, field, optional event site: typed in, private |
| C02 Plan my side 2 of 3 | Side name, color, cap, optional co-leaders; the opponent as a name (optional color and size); soft unticked invite for their leader |
| C03 Plan my side 3 of 3 | Paste a Discord/Google Form export (or upload a CSV, or skip): 176 rows, columns matched |
| C04 Raven is ready | Live Raven link, import result, next steps (not gates) |
| C05 (390) | Step 1 on a phone |
| C06 Copy from a past plan | Units, SOP, nets, questions from Raven's last plan; players never copy |

### 04 · Faction workspace
| Board | What it shows |
|---|---|
| E01 / E02 Faction overview | Event facts you typed in; Raven 164/200; readiness for Raven's send |
| E03 No access | Unit leader opens roster editing |
| E04 Recruiting | Raven link, bring your own roster, Raven's cap and waitlist, questions |
| R01–R06 | Raven roster, empty, import (discord-raven-signups.csv), change requests, phone |
| H01–H03 | Units builder, tap to move, view only (unit leader) |

### 05 · Briefing, maps, comms
| Board | What it shows |
|---|---|
| B01–B04 | OPORD, comms, SOP, leaders' annex, field rules copied from the event's site; print |
| MP1 / MP2 | Raven's map: AO drawn from the event's field map, base layer, points, zones |
| MP3 | Player map view |
| CM1 | Email Raven, its leaders or staff |
| CM2 | Raven's nets; conflict inside Raven; the event's marshal net marked to avoid |

### 06 · Players
| Board | What it shows |
|---|---|
| P01 Join Raven (desktop) | The leader's link: no side picker, tickets from the event's site, one privacy sentence |
| P02 / P02a | Join on a phone, signed in / no account yet (link from Discord) |
| P03 / P03b | Raven full (Raven's waitlist), link closed, waiting for Raven staff; waitlist states |
| P04 | You joined Raven |
| P05 / P06 / P08 | My assignment; ask to change squad |

### 07 · Send to Tracking (handoff)
| Board | What it shows |
|---|---|
| G01 | Raven's check and preview; only Raven is sent |
| G02 / G02b | Confirm; scheduled send on hold (tile test failed) |
| G03 / G04 | Raven in Tracking (one game, one link); one part failed |
| G05 | Who on Raven is ready; the gate is the event's |
| G06 | Send update to Raven's game (AO redrawn, briefing edit, role) |
| G07 / G08 / G11 | Tracking web, iOS game and Event briefing (proposed) |
| G09 | Handoff map for one side |
| G10 (Path B) | Small-field organizer switches between Blue and Red games |

### 08 · Settings + states
| Board | What it shows |
|---|---|
| S01 Account | Owned plans go to faction staff on deletion |
| S02 | Free during beta |
| S03 Raven staff and permissions | Faction leader, faction staff, platoon/squad leader, player; nobody outside Raven |
| S04 Danger zone | Withdraw Raven (end Raven's game), delete an empty plan |
| X01 / X02 | Offline + unsaved; empty states |

### 09 · Path B: small-field annual event (secondary, after the beta)
| Board | What it shows |
|---|---|
| K01 Copy last year's event | The main start: field map and rules kept with the field; sides, briefing, questions copied; email last year's players |
| K02 Event page | One level: two sides with auto-balance (friends together), single-level squads, one-page briefing, field map reused, radio optional, send both |
| K03 Sign-up page | One page; the field assigns sides; "Play with" instead of a side picker |
| K04 Gate (390) | Check-in and walk-ups on a staff phone; walk-up goes to the smaller side |

### 10 · Later: promoter listing (optional)
| Board | What it shows |
|---|---|
| PR1 A promoter lists a big event | Not needed by path A. Kept as one board for later. |

**Changed in this rework:** every board on pages 03–08 plus CV, DS2, DS3, M01, M02, A02, A04, A05, G10.
**Added:** K01–K04 (path B, small-field annual event), PR1. **Removed:** the promoter boards PR2 (approve leaders) and
PR3 (head counts), and the earlier path B "send both" dialog. The old organizer meanings of P01, C01–C04, S03 and S04 are
replaced.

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

## 7. Review response (first round, still in force)

ADVERSARIAL-REVIEW.md findings were fixed in fd37f15 (B1–B4, M1–M19, minors, nits; see that commit's PR comment on
#969). The rework keeps those fixes and changes their scope: B4 side leaks are now structural (one side per plan); M1
staff on game day applies to path B only; M8 gate check-in belongs to the event (path A) or K04 (path B).

## 8. My adversarial pass and what the next independent review should check

I walked BARON's path end to end with nobody else on BLUFOR: M01 → A01 → O02 → C01 → C02 → C03 → C04 → E04 → R04 →
H01 → B01 → MP2 → CM2 → G01 → G02 → G03 → G05 → G06. Fixed on the way: every "from the listing" and promoter
mention in path A; the opponent's "own game" lines; the S03 promoter role; the tile-test reason for G02b.

The independent review should check:

1. **Alone means alone.** Search every path A board for anything that assumes or nags about a promoter or the other
   side. The only allowed hook is C02's unticked invite.
2. **Minutes to value.** Count steps and fields from O02 to a live link (C01–C04). Is anything asked that can wait?
3. **Paste import.** C03 shows a happy paste. What does a messy Google Form export (merged name column, no callsign)
   look like? R03/R04 cover CSV mapping but not paste.
4. **Map without a listing.** MP2 says the AO is drawn from the event's PDF field map. Is there a way to put the PDF
   under the map to trace it? (Not drawn.)
5. **Raven privacy.** Nothing of Raven reaches anyone outside Raven staff and players: S03, G09 "not sent", P01.
6. **Path B speed.** K01 → K02 → K03 → K04: is year two really minutes? Is the field map/rules "saved with the field"
   model clear, and who owns it if the staffer leaves?
7. **Path B must not slow path A.** Nothing in path A screens should depend on the event level (K02).
8. Contrast, clipping and 390 layouts on the new boards (C01–C05, O02, M01, M02, K01–K04).
9. Still open from my pass: O01 has no "sides I help plan" group for faction staff; P08 cannot switch sides (a player
   who wants Red Cell leaves Raven), and P05/P06 do not say so.

## 9. Video story notes

**Path A (the main video, ~90 s).** BARON leads Task Force Raven at OP: KESTREL RIDGE; the promoter and Red Cell do not
use BLUFOR. (1) Landing: "Run your side like a unit" → Plan my side. (2) C01–C03: types the event, names Raven,
pastes his Discord form export: 176 rows matched. (3) C04: the Raven link is live; he posts it in Discord. (4) E04 → H01:
players come in; he drags squads together. (5) B01 → MP2: writes the OPORD, draws the AO from the event's PDF map.
(6) G01 → G02: sends Raven to Tracking the evening before. (7) G08 on a phone: a player downloads the map and reads the
briefing offline. End card: "Your side. Your system. Nobody else has to switch."

**Path B (a short second video, ~45 s).** Dee runs Cedar Hill's Winter Op once a year. (1) K01: copy last year's
event, new date, email last year's players. (2) K02: auto-balance two sides, friends together; publish the one-page
briefing. (3) K03: players sign up. (4) K04: game morning, check-in and walk-ups at the gate. (5) G10: she switches
between Blue and Red in Tracking.

## 10. Open questions for Hex

1. Beta: which faction, at which real event? Path A needs one real faction leader (you, or one you know).
2. Path B persona check: is Cedar Hill's "one-day, 40–150 players, copy last year's event" the right shape, and do you
   have a field in mind for its first run after the beta?
