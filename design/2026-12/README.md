# BLUFOR Planning — screen set (2026-12, revised after review)

Rally Point Zero (RP0, this repo) is revived as **BLUFOR Planning**, the pre-event planning website of the BLUFOR
family. The live field app (erichexter/airsoft-app) is **BLUFOR Tracking**. Both use one BLUFOR account, one design
system and one header with a product switcher (Planning · Tracking).

- **Penpot:** file "BLUFOR Planning — screens (2026-12)", project "Ares Clone (agent)":
  http://wolf-prime.tailc17728.ts.net:9001/#/workspace?team-id=34592f18-f2b7-8065-8008-c815378179a7&file-id=26b79641-8324-808b-8009-0c6c50bbc43e
  Nine pages, 71 boards.
- **Exports:** [boards/](boards/), one PNG per board at 1x.
- **Review:** [ADVERSARIAL-REVIEW.md](ADVERSARIAL-REVIEW.md). Section 7 below lists what was done for each finding.
- **Current app reference:** [current-app/](current-app/).
- **Source:** [src/](src/). `lib.js` is the BLUFOR 1.0.2 kit copied verbatim; `lib26.js` adds the Planning widgets,
  the sample data every board uses (one fixture: `PLAYERS`, `BRIEF`, `NETS_RAVEN`, `TIMES`, `PACK`) and the
  contrast-fixed control widgets. With the Penpot MCP pipeline up
  (`PENPOT_PROJ=34592f18-f2b7-8065-8008-c81959830a4c scripts/penpot-mcp-connect.sh 26b79641-8324-808b-8009-0c6c50bbc43e`):
  `python3 src/run.py bx src/e01.js` rebuilds and exports one board. `run.py` refuses to run on any other Penpot file.

## 1. Decisions applied (Hex defaults, 2026-12-05; Hex can overturn them)

| # | Decision |
|---|---|
| Q1 | Planning lives at the path `blufor.hexception.com/plan`: same origin as Tracking web, one session. |
| Q2 | The repo is renamed later; copy is unchanged. |
| Q3 | One Tracking game per faction for v1. Event staff join every faction's game; marshals switch with Tracking's game switcher (G10). |
| Q4 | No magic link (Tracking has none). REQUIREMENTS §9 to be updated. |
| Q5 | Field moves made in Tracking win until the organizer chooses; Send update shows the conflict (G06). |
| Q6 | Planning embeds Tracking web's existing map editor (shared package, Planning storage adapter). No second editor. REQUIREMENTS §12 "interactive mapping out of scope" is overtaken. |
| Q8 | Public sign-up and CSV import, joined by email. Payment stays on the ticket site. REQUIREMENTS §11 to be updated. |
| Q9 | Billing undecided. Boards show only "Free during beta"; no other promise. |
| Q10 | The app is dark only. Light theme exists only for the A4 print briefing. |
| Q11 | The other side is hidden by default; the organizer may allow it. Applies to roster, briefing sections, points, zones, radio nets and files. |
| Q12 | Loadout and chrono are deferred (later, see section 6). |
| Q13 + REQUIREMENTS §8 | Planning is online only. Offline briefing, radio plan and files reach players through a proposed Tracking **Event briefing** (read-only document per game, cached offline, separate from orders). NEW TRACKING WORK. The briefing display channel (#794/#806/#808), if wanted, is a Tracking screen. |
| Q14 | Radio channels are legal lists by region: US FRS/GMRS/MURS (GMRS needs a license), EU PMR446; licensed bands only by opt-in. |
| Q15 | Close the stale UI PRs with a link to this design; salvage server logic (frequency audit log, EventOwner) only if it passes review. |

## 2. Product boundary

| | BLUFOR Planning | BLUFOR Tracking |
|---|---|---|
| When | Weeks before the event, up to sending to Tracking | Game day, and the evening before to sign in and download |
| Where | Web only (desktop first, solid mobile web) | iPhone, Android, web |
| Network | **Online only.** One offline banner, Publish and Save draft off until reconnect, unsaved-change protection (X01). No offline mode, no sync queue. | **Works offline.** Map pack, roster, orders, proposed Event briefing. |
| Owns | Sign-up, roster, CSV import, change requests, factions and units, briefing, map preparation, files, radio plan, announcements, event staff, event times | Sessions, live map, orders, reports, TAK, join codes, gate QR |

**Words.** Planning says "Send to Tracking" for the handoff. Before game start Planning shows **In Tracking · Sat 09:00**
(Tracking state Scheduled). "Live in Tracking" is used only when Tracking says Active. After sending, the sidebar item
is "Tracking".

**The handoff (G01–G11)**, in sending order (players are told only after every part arrived):

1. One game per side (`POST /events`), with the game start. End time and time zone stay in Planning (NEW TRACKING WORK).
2. Event staff in every game: organizer and co-organizers as FactionLeader, marshals as Marshal (roster import).
   Tracking requires orders and points to be authored by a roster member of that game.
3. Units, then roster (callsign, unit, role; leaders are member roles).
4. Map: AO, grid, base layer, and only the points and zones for that side or for all sides.
5. Event briefing for that side (NEW TRACKING WORK).
6. First order: "Download the event map before you drive out" (plain text order).
7. Invites: Tracking's invite email to every rostered player (sign in with that email; no code needed), and one join
   code per side for walk-ups with `maxUses` = side roster + 10% (Tracking's cap is 300; a side over 300 gets one code
   per platoon, or Tracking raises the cap). Codes expire at game start + 24 h (Sun Dec 13, 09:00); Planning shows that
   time and the uses left. Planning never shows a gate QR image (it lasts 4 hours); the gate QR is made on game
   morning in Tracking.

**Map pack preparation (B3, M6).** Tracking never fetches tile URLs, so Planning tests one tile at the AO center at the
lowest and highest zoom when the base layer is saved and again in the G01 check (Required). Zoom is capped at 18
(Tracking's event-pack maximum). Pack size uses Tracking's formula: tiles × 50 KiB, warn above 12,000 tiles, refuse
above 40,000. The sample AO is about 260 tiles, about 13 MB. If any map part changes after players could have
downloaded, Send update tells them to download again (G06).

After sending, Planning changes reach Tracking only through **Send update** (G03, G06): conflicts with field moves,
greyed changes Tracking cannot take (unit rename), side switches (leave one game, join the other), role changes (as a
roster re-import, the only route Tracking has). Faction leaders can send their own side.

## 3. Handoff calls: verified or NEW

Evidence paths are in erichexter/airsoft-app `services/FieldCoord.Api/` (checked 2026-12-05). G09 shows the same table.

| # | Planning | In each Tracking game | Call · evidence | Status |
|---|---|---|---|---|
| 1 | Event × each side | Game (Scheduled) with StartsAt | `POST /events` · Program.cs:251 | Verified |
| 2 | End time, time zone | — | Event has `StartsAt` only · Domain.cs:35 | **NEW TRACKING WORK** |
| 3 | Organizer, co-organizers, marshals | FactionLeader / Marshal members | `POST /events/{id}/roster` (role column) · Program.cs:419 | Verified |
| 4 | Platoons, squads | Units (Platoon \| Squad) | `POST /events/{id}/units` · CommandEndpoints.cs:21; `UnitKind` · Hierarchy.cs:34 | Verified |
| 5 | Roster: callsign, unit, role | Members | `POST /events/{id}/roster` · Program.cs:419 | Verified |
| 6 | AO, grid, base layer | Boundary, grid, basemap | `PUT …/boundary`, `/grid`, `/basemap` · AoConfigEndpoints.cs:29,31,38 | Verified |
| 7 | Points, zones (side-filtered) | POIs, zones | `POST …/pois` · GameplanEndpoints.cs:24; `POST …/zones` · ZoneEndpoints.cs:38 | Verified |
| 8 | Briefing sections, radio plan, files | Event briefing | none: orders are plain text ≤ 1000 chars (FieldCoordDb.cs:163), no pin or edit (GameplanEndpoints.cs:63,129,223) | **NEW TRACKING WORK** |
| 9 | Download reminder | First order | `POST …/orders` · GameplanEndpoints.cs:63 | Verified |
| 10 | Rostered players | Invite email (sign in by email) | `POST …/invites` · Program.cs:576 | Verified |
| 11 | Walk-ups | Join code, side roster + 10%, ≤ 300 uses, expires start + 24 h | `POST …/join-codes` · JoinCodes.cs:328; limits JoinCodes.cs:111-115, 117-131 | Verified |
| 12 | Move a player after sending | Member unit | `PUT …/members/{w}/unit` · CommandEndpoints.cs:85; admin-gated (FactionLeader or Marshal) · EventAccess.cs:44 | Verified |
| 13 | Role change after sending | Member role | roster re-import · Program.cs:419 (no role on the unit call, CommandEndpoints.cs:249) | Verified |
| 14 | Unit rename | — | no unit update route · CommandEndpoints.cs:21,54 | **NEW TRACKING WORK** |
| 15 | Game-day view (G05) | Signed in, phone ready | `GET …/roster` · Program.cs:563; fields `signedUp`, `checkedIn`, `keyIssuedAt` · Program.cs:925 | Verified |
| 16 | Gate scan, map downloaded, Planning link | — | none | **NEW TRACKING WORK** |
| 17 | End or cancel | End both games (never delete) | `POST /events/{id}/end` · EventLifecycleEndpoints.cs:121 | Verified |

## 4. Tracking API additions required

Needed for the boards as drawn (each board carries a lime "NEW TRACKING WORK" tag where it relies on one):

1. **Event briefing** per game: read-only Markdown sections with an audience (all / leaders), file attachments,
   versions, cached offline on iOS and Android, readable without acknowledging. Separate from orders (B1, M15, Q13).
   Boards: B01, MP1, MP3, G01, G04, G06, G08, G09, G11.
2. **Event end time and time zone** on the game (M5). Boards: G01, C01.
3. **Planning link** on the game (`planningEventId` + URL) and the "Planned in BLUFOR Planning" banner and card on
   Tracking web, iOS and Android (G07, G08).
4. **Gate scan record** on game day, separate from joining and from `checkedIn` (M8). Board: G05.
5. **Unit rename** (`PUT /events/{id}/units/{unitWireId}`) (M4). Board: G06.
6. **Event grouping in the game switcher** for staff in several games of one event (M1). Board: G10.
7. **Help page** "Download the map before you go" (G02).
8. **Family tokens in Tracking web**: button fill #2F6BEB, link #6B9BFF, control border #636B7E, Inter (M16).
9. **Shared map editor package** extracted from `apps/web` Editor.tsx and BaseLayerPanel.tsx, with a storage adapter (Q6).
10. **Product switcher** in the Tracking web header (Events + Settings today, EventLayout.tsx:31-33) (G07).

Optional, not needed for v1: a "map downloaded" report per member (G03 says Tracking does not report it); a join-code
cap above 300 (per-platoon codes cover large sides today); a callsign uniqueness check in roster import and a unique
index (Planning checks per side before sending).

Not needed (the design no longer relies on them): a default callsign on the account, a session/device list, a
joined-at time, a role field on the unit call.

## 5. Boards

Requirement references are to [REQUIREMENTS.md](../../REQUIREMENTS.md). Issue numbers are GitHub issues/PRs in this repo.

### 00 · Cover, 01 · System
| Board | What it shows | Covers |
|---|---|---|
| CV Cover | Family, Send to Tracking in the middle, page index | — |
| DS1 Tokens | Tracking web base + kit warn/ink; WCAG AA fixes (button 4.8:1, link 6.1:1, control border 3.1:1); Raven teal, Red Cell orange; light set for print only | Design system, M16 |
| DS2 Components | Shared controls (contrast-fixed), header + switcher, sidebar, chips (Draft, Published, In Tracking, Live in Tracking), table, squad card, steps, tabs, NEW TRACKING WORK tag, states | Components |
| DS3 RP0 → BLUFOR | Kept, changed, dropped | Review of the soft-modern direction |

### 02 · Family site + account
| Board | What it shows | Covers |
|---|---|---|
| M01 / M02 Family landing | Both products; Plan → Send to Tracking → Play; Free during beta | milsim-site landing, Minor 3 |
| A01 / A03 Sign in or create account | One form (`POST /auth/enter`); A03 has the new-account hint | §9, M11 |
| A02 New account | Name only, "Not you? Undo (for 10 minutes)" | M12 |
| A04 Sign-in errors | Wrong password, 5-minute lockout, not confirmed, session ended, undo window closed, no connection | Claims 23, 24 |
| A05 Event staff invite | What a faction leader accepts, with the side boundary | M18 |

### 03 · Organizer home + create event
| Board | What it shows | Covers |
|---|---|---|
| O01 / O03 My events | Organize / play in; "Open in Tracking ▾" picks the side game | M1 |
| O02 First run | Templates; start from a Tracking game | Minor 15 |
| O04 Loading, O05 Could not load | Skeleton; error with id, no status code | States |
| C01–C04 Create event | Gate opens, game starts, game ends, time zone; sides (invites at Publish); players (name and callsign always asked, waiver link); review | §4, M5, M18, Minor 12 |
| C05 Create event (390) | Mobile layout with all time fields, Save draft and Cancel | Minor 13 |
| C06 Duplicate a past event | New dates first; what to copy | §4, Nit 5 |

### 04 · Event workspace
| Board | What it shows | Covers |
|---|---|---|
| E01 / E02 Overview | Readiness (required vs recommended, leader gaps listed); phone: send needs a computer | M9, Minor 14 |
| E03 No access | Leader opens roster editing: view the roster instead | M19 |
| E04 Registration | Link, places, waitlist offer window, cap rule, questions | M10, Nit 12 |
| R01 / R06 Roster | Club column, side column; cross-side Move disabled; side under callsign on phone | M13, M16 |
| R02 Roster empty | Three ways in | Empty state |
| R03 / R04 Import CSV | Match columns (Club); errors incl. duplicate callsign per side; updates keep player values; "Add 300, update 15" | M13, Minor 11 |
| R05 Change requests | Decide panel; Tracking timing after sending | M4 |
| H01 Factions & units | Totals match squads; not-assigned list consistent; keyboard path; "changed since you opened this" | M9, M18, Minor 19 |
| H02 Move a player (390) | Tap, then pick a squad | Mobile |
| H03 View only (leader) | Leader menu; other side hidden | M19, Q11 |

### 05 · Briefing, maps, comms
| Board | What it shows | Covers |
|---|---|---|
| B01 Briefing editor | Side audience per section; "In the Event briefing" toggle (NEW); edit lock | B1, B4, M18 |
| B02 / B03 Player briefing | Raven sections only; times from Event details | B4, M5 |
| B04 Print (light, A4) | Raven comms plan on legal channels; page 1 of 1 | M9, M17, Nit 11 |
| MP1 Map resources | Tile test, zoom 13–18, pack size, sides on points and files, files to Event briefing (NEW) | B3, B4, M6, M15 |
| MP2 Map editor | Embedded Tracking editor: base layer options, tile test, Tracking point/zone types, side per item | Q6, M7, Minor 17 |
| MP3 Maps, player (390) | Files also in Tracking › Event briefing (NEW) | M15 |
| CM1 Announcements | Recipients line fixed; time change started from Event details; bounced addresses | M5, Minors 8, 9 |
| CM2 Radio plan | US channels, side per net, conflict wording for faction leaders, CHIRP CSV and print card, change log by side | B4, M17, Minor 22, #897–#904 |

### 06 · Players
| Board | What it shows | Covers |
|---|---|---|
| P01 Sign-up (public, desktop) | Name, callsign, club, ticket, contact, waiver; one privacy sentence | M11 |
| P02 Sign-up, signed in (390) | Callsign rule (32 characters, free on your side) | M12, M13 |
| P02a Sign-up, no account (390) | Account fields and event fields on one page | M11 |
| P03 Full, closed, waiting | Edge states | — |
| P03b Waitlist | Position, offer with deadline, expired, moved in | M10 |
| P04 You are signed up | What happens next | Nit 8 |
| P05 / P06 My assignment | Countdown to 06:30, self-check for Tracking, nets on FRS, give up my place | M5, M10, Minor 6 |
| P08 Request a change | Pending state; Tracking timing | M4 |

### 07 · Send to Tracking (handoff)
| Board | What it shows | Covers |
|---|---|---|
| G01 Check and preview | Required incl. tile test, pack limits, unique callsigns, code sizes; items both sides can see; what each game gets | B2, B3, B4, M6, M13 |
| G02 Confirm | Order of steps; invite email; first order; help page (NEW) | B1, B2, B3 |
| G02b Scheduled, on hold | Banner, change or cancel, hold when a required check breaks | M3 |
| G03 In Tracking | Join links with real expiry and uses; gate QR made in Tracking; signed in / phone ready; side picker | B2, M1, M2 |
| G04 One part failed | Players not told yet; retry the failed part; sending log | B3 |
| G05 Game day | Signed in, phone ready (existing fields); gate scan (NEW) | M8, Minor 7 |
| G06 Send update | Conflict, side switch, role via re-import, Event briefing edit (NEW), download again, rename Tracking cannot take | M4, B1, B3 |
| G07 Tracking web (proposed) | Banner and ownership card, marked proposed | Minor 16 |
| G08 Tracking iOS game (proposed) | Event briefing row (NEW), 13 MB download | M6, B1 |
| G09 Handoff map | Section 3 as a board | B1, B2, claims |
| G10 Marshal switches games | Existing switcher; event grouping (NEW) | M1 |
| G11 Event briefing (proposed) | Offline read-only document with files | B1, M15, Q13 |

### 08 · Settings + states
| Board | What it shows | Covers |
|---|---|---|
| S01 Account | Name and email only; deletion lists each owned event and who gets it | M12, M14, claim 25 |
| S02 Plan and billing | Free during beta only | Q9 |
| S03 Event staff | Staff list with ⋯ menus; complete role matrix | M19, Minor 18, PRs #431, #434, #439 |
| S04 Danger zone | Cancel before/after sending (end games, never delete); remove a side only when empty | M14 |
| X01 Offline + unsaved | Online-only copy, no queue | Minor 2 |
| X02 Empty states | Briefing, AO, requests, announcements, game day, players | Minor 21 |

## 6. Current app inventory

The deployed front end (https://green-forest-02e38090f.6.azurestaticapps.net) shows only sign-in pages without an
account (screenshots in [current-app/](current-app/)). The API answers 404 on `/`, `/health`, `/api/health` and 401 on
`/api/events`: it is up. No data was created.

| Route (web/src/main.tsx) | Exists today | Designed as |
|---|---|---|
| `/auth/*` (login, magic link, reset) | Card forms, no sign-up link | A01–A04 (magic link dropped) |
| `/dashboard`, `/events` | Event list, create dialog, duplicate | O01–O05, C01–C06 |
| `/events/:id` | Summary cards, edit, commander controls | E01, E02, E04 |
| `/events/:id/player` | Overview with countdown, assignment, previews, change request | P05, P06, P08, B02, B03, MP3 |
| `/events/:id/briefing` | Markdown sections, attachments | B01–B04 |
| `/events/:id/maps` | Links and uploads | MP1–MP3 |
| `/events/:id/roster`, `/hierarchy`, `/roster/import`, `/change-requests` | Roster, builder, CSV import, requests | R01–R06, H01–H03 |
| `/events/:id/notifications` | Email blast | CM1 |
| `/profile` | Read-only profile | S01 |
| (EventFrequencies component, unused) | Frequencies per faction/platoon/squad | CM2 |
| (not in the data model) | Public sign-up, multiple factions, check-in, billing | P01–P03b, C02, G05, S02 |

**Later (deferred):** loadout and chrono (Q12); stress boards with 32-character callsigns, 64-character unit names and
360 px phones (Minor 20); the bell and Help pages (Nit 10); the phone home for "I play in" (part of Minor 14); sending to
Tracking from a phone; a GeoTIFF/MBTiles upload that makes the tile URL for the organizer (M7 draws the options and a
how-to link); roster "changed since you opened it" on R01 (drawn on H01 only).

## 7. Review response (finding by finding)

| Finding | Done |
|---|---|
| B1 Pinned orders | Fixed. Event briefing (NEW TRACKING WORK) replaces pinned orders; one plain first order; G06 edits replace the Event briefing version (B01, G01, G02, G04, G06, G08, G09, G11). |
| B2 Join codes | Fixed. Invite email for rostered players; per-side codes with roster + 10% uses, ≤ 300, per-platoon codes above; real expiry; no QR image in Planning (G01, G02, G03, G09). |
| B3 Base layer | Fixed. Tile test in Planning (Required); invites last; G04 shows players not told; "download again" after a map change (MP1, MP2, G01, G02, G04, G06). |
| B4 Side leaks | Fixed. Side on sections, points, zones, nets, files; side-filtered sending; faction-leader conflict wording; change log by side; G01 lists items both sides see; S03 "view own side" (B01, B02, MP1, MP2, CM2, G01, G09, S03, H03). |
| M1 Staff on game day | Fixed (G09 row 3, G10, G03 and O01 side picker). |
| M2 "Live" | Fixed ("Send to Tracking", "In Tracking · Sat 09:00", "Live" only when Active; sidebar "Tracking"). |
| M3 Scheduled state | Fixed (G02b). |
| M4 Changes after sending | Fixed (G06, R05, P08). |
| M5 Times | Fixed (C01, C05, C04, G01, CM1, P05, P06, B02, B04, G06). |
| M6 Zoom and size | Fixed (zoom 13–18, Tracking formula; MP1, MP2, G01, G02, G08). |
| M7 Drone survey | Fixed as far as v1 goes (MP2 options + how-to); upload deferred. |
| M8 Check-in | Fixed (G05 "Game day", existing fields, gate scan NEW; M01/M02 claim removed). |
| M9 Sample data | Fixed (one fixture in lib26; E01, H01, H03, B04, G07, R01). |
| M10 Waitlist | Fixed (P03b, E04, P05/P06 give up my place). Waitlist moves after sending go through Send update. |
| M11 Text-link phone path | Fixed (P02a, A02, A03, one privacy sentence). |
| M12 Default callsign | Fixed (dropped; callsign per event, 32 characters). |
| M13 Duplicate callsigns, cross-side moves | Fixed (R04, P02, P02a, G01, R01). |
| M14 Cancel, remove side, delete account | Fixed (S04, S01, A04). |
| M15 Offline files | Fixed by the Event briefing (NEW TRACKING WORK). |
| M16 Contrast | Fixed (DS1 tokens; all boards rebuilt). |
| M17 Radio | Fixed (CM2, B04, P05, P06, H03; P07 removed with loadout). |
| M18 Staff onboarding, two editors | Fixed (invites at Publish, A05, B01 lock, H01 banner); R01 deferred. |
| M19 Leader nav and permissions | Fixed (H03, E03, S03). |
| Minors | Fixed: 1–9, 11–13, 15–19, 21, 22. Partly: 10 (note), 14 (E02). Deferred: 20. |
| Nits | Fixed: 1–9, 11, 12. Deferred: 10. |
| Section 5 claims | Fixed: 3–7, 9, 10, 12–18, 20, 21, 23–26, G07 header, DS1 tokens, leaders placing players (faction leaders, admin-gated). Kept: A01 same session (true under Q1); G08 back label "Games" follows the 1.0.3 H14 design (unverified). Not a finding: "any member may move any member" — EventAccess.cs:44 gates `PUT …/members/{w}/unit` on CanAdminEvent. |

## 8. Open questions for Hex

1. Overturn any default in section 1?
2. Approve the Tracking API additions in section 4 (owner: airsoft-app). Items 1–3 block the handoff as drawn.
3. Is "one map with both sides" a v2 goal (a faction level in Tracking)?
4. Billing: plans, prices, who pays, and whether Tracking is included.
5. Loadout and chrono: when, and in which product (the gate is Tracking's domain).
6. Briefing display channel (#794): wanted? If yes, it is a Tracking screen.
7. Does the GeoTIFF/MBTiles upload that produces a tile URL belong in v1?
