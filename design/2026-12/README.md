# BLUFOR Planning — screen set (2026-12)

Rally Point Zero (RP0, this repo) is revived as **BLUFOR Planning**, the pre-event planning website of the BLUFOR
family. The live field app (erichexter/airsoft-app) is **BLUFOR Tracking**. Both products use one BLUFOR account,
one design system and one header with a product switcher (Planning · Tracking).

- **Penpot:** file "BLUFOR Planning — screens (2026-12)", project "Ares Clone (agent)":
  http://wolf-prime.tailc17728.ts.net:9001/#/workspace?team-id=34592f18-f2b7-8065-8008-c815378179a7&file-id=26b79641-8324-808b-8009-0c6c50bbc43e
  Nine pages (00 Cover to 08 Settings + states), 64 boards.
- **Exports:** [boards/](boards/), one PNG per board at 1x.
- **Current app reference:** [current-app/](current-app/): screenshots of the deployed RP0 front end and the
  milsim-site landing page.
- **Source:** [src/](src/). `lib.js` is the BLUFOR 1.0.2 kit copied verbatim from
  `airsoft-app/design/1.0.2/src/lib.js`; `lib26.js` adds the Planning widgets. One file per board.
  With the Penpot MCP pipeline up (`scripts/penpot-mcp-connect.sh 26b79641-8324-808b-8009-0c6c50bbc43e`):
  `python3 src/run.py bx src/e01.js` rebuilds and exports one board; `python3 src/run.py names` lists the boards.
  `run.py` refuses to run when the editor session is on any other Penpot file.

## 1. Product boundary

| | BLUFOR Planning | BLUFOR Tracking |
|---|---|---|
| When | Weeks before the event, up to go-live | Game day (and the evening before, to join and download) |
| Where | Web only (desktop first, solid mobile web) | iPhone, Android, web Command |
| Network | **Online only.** One banner when the connection drops ("You are offline. Reconnect to keep editing"), unsaved-change protection, nothing more (X01). No offline mode, no download states, no sync queue. | **Works offline.** Offline map pack, roster, orders, check-in at the gate. |
| Owns | Sign-up, roster, CSV import, change requests, factions and units, briefing, map preparation (AO, base layer, zoom range, POIs), files, radio plan, announcements, event team and permissions | Sessions, live map, positions, live orders, reports, TAK, join codes, gate QR |

The handoff is where the online/offline line is crossed. Go live (G01–G04):

1. creates **one Tracking game per faction** (Tracking units are `Platoon | Squad` only, `UnitKind` in
   `services/FieldCoord.Api/Hierarchy.cs`, and a side must not see the other side's positions);
2. sends units, roster, AO boundary and grid, base layer, **zoom range**, POIs, briefing sections marked "In Tracking"
   (as pinned orders) and the radio plan (as the Comms order);
3. creates invite links and gate QR codes per faction;
4. tells the organizer, and emails players, to **download the event map in BLUFOR Tracking before they drive out**
   (G02, with a link to the Tracking docs page "Download maps before you lose signal"), and pins that as the first order.

Map resources are prepared for a clean offline pack: the AO boundary sets the pack bounds, the zoom range (13–19 in the
sample) and the estimated pack size are shown in Maps (MP1, MP2), and the editor warns above 500 MB. Files (PDF, PNG,
KMZ) stay in Planning for reading and printing before the event; MP3 and P05 point players to Tracking for the field.

After go-live, Planning changes do not flow automatically: they collect in "Send update to Tracking" (G03, G06), so
nothing moves under a player in the field without the organizer choosing it. G09 maps every object to its Tracking API
call. Not sent: emails, emergency contacts, ticket numbers, waivers, loadouts, sign-up answers, change requests,
announcement history.

Tracking-side indicators: G07 (web Command, "Planned in BLUFOR Planning" banner + who owns what) and G08 (iOS game
detail: squad from Planning, Download map for the field, Open in Planning).

## 2. Boards

Requirement references are to [REQUIREMENTS.md](../../REQUIREMENTS.md) sections. Issue numbers are GitHub issues/PRs
in erichexter/milsim-planning.

### 00 · Cover, 01 · System
| Board | What it shows | Covers |
|---|---|---|
| CV Cover | Family, go-live in the middle, page index | — |
| DS1 Tokens | Tracking web tokens unchanged + 5 Planning additions (faction blue/red, raised, chip fills), light set, type scale | Brief: design system |
| DS2 Components | Shared BLUFOR controls; Planning header + switcher, event sidebar, chips, table, squad card + drag, wizard steps, tabs, stat card, offline banner, skeleton, error card | Brief: components |
| DS3 RP0 → BLUFOR | What was kept, changed and dropped from the soft-modern direction | Brief: review the existing direction |

### 02 · Family site + account
| Board | What it shows | Covers |
|---|---|---|
| M01 / M02 Family landing (1440, 390) | Both products, Plan → Go live → Play, Planning features, "Free during beta" | milsim-site landing (replaces it) |
| A01 / A03 Sign in or create account (1440, 390) | One form for new and returning (`POST /auth/enter`), same as Tracking 1.0.3 | §9 Authentication, shared account |
| A02 New account | "Account made for <email> — Not you? Undo", default callsign, return to the sign-up link | §9 Account creation |
| A04 Sign-in errors | Wrong password, locked out, not confirmed, session ended, deleted, offline | Error states |

### 03 · Organizer home + create event
| Board | What it shows | Covers |
|---|---|---|
| O01 / O03 My events (1440, 390) | Upcoming: events I organize (state, readiness) and events I play in; live event opens in Tracking | §5 Event setup |
| O02 First run (empty) | Templates (blank, weekend milsim, skirmish day) | Empty state |
| O04 Loading, O05 Could not load | Skeleton in the real layout; error with id and Try again | Loading / error states |
| C01–C04 Create event 1–4 (1440) | Basics, sides and factions, how players join, review; draft saved after step 1 | §4 Event management, §6 Event |
| C05 Create event 1 of 4 (390) | Mobile layout of the wizard | Mobile |
| C06 Duplicate a past event | Pick what to copy; players never copy | §4 "Duplicate events from previous templates" |

### 04 · Event workspace
| Board | What it shows | Covers |
|---|---|---|
| E01 / E02 Event overview (1440, 390) | Stats, go-live readiness (required vs recommended), registration, activity | §5 Event setup |
| E03 No access | Player/leader opens an organizer page; same frame for unknown/deleted event | Permission denied |
| E04 Registration | Sign-up link + QR, places per faction, waitlist, questions, approval | Public sign-up (brief) |
| R01 / R06 Roster (1440, 390) | One table for both sides, tabs, filters, bulk actions; emails for leadership only | §4 Roster, §9 Data visibility |
| R02 Roster empty | Import CSV, open sign-up, add by hand | Empty state |
| R03 / R04 Import CSV | Match columns (sample-roster.csv fields + extras), check rows (new, updates, warnings, errors), invite email | §4 Roster import, §7 Registration system |
| R05 Change requests | Waiting list + decide panel with room check and note | §5 Roster change workflow |
| H01 Factions & units builder | Faction tabs, command, platoons → squads, not-assigned grouped by team, drag in progress | §4 Hierarchy, brief: drag/drop |
| H02 Move a player (390) | Tap, then pick a squad in a sheet (no drag on phones) | Mobile |
| H03 View only (leader) | Platoon leader's read-only structure | §3 Platoon/Squad leaders |

### 05 · Briefing, maps, comms
| Board | What it shows | Covers |
|---|---|---|
| B01 Briefing editor | Sections with audience (all / one faction / leaders), rich text with images (drag/drop), attachments, "In Tracking" toggle, publish + notify | §4 Event information, #810 |
| B02 / B03 Briefing, player view (1440, 390) | Only readable sections, "changed" markers | §5 Player workflow |
| B04 Briefing print (light, A4) | Print / save as PDF for the paper copy at the gate | §8 "PDFs for offline", light theme |
| MP1 Map resources | Event map (to Tracking) checklist; files and links with setup notes | §4 Map resources |
| MP2 Map editor | AO, POIs, base layer, zoom range for the Tracking offline pack (same editor as Tracking web) | Brief: AO, POIs |
| MP3 Maps, player view (390) | Map preview, files, "In the field: BLUFOR Tracking" | Online/offline boundary |
| CM1 Announcements | Audience, recipient count, history with delivery results | §4 Notifications |
| CM2 Radio plan | Nets, primary/alternate, conflict and band checks, JSON export, change log | #897–#904, PRs #926, #951 |

### 06 · Players
| Board | What it shows | Covers |
|---|---|---|
| P01 / P02 Event sign-up (1440 public signed-out, 390 signed-in) | Event facts, places left, account step, side, callsign, team, ticket, emergency contact, waiver | Brief: public registration |
| P03 Sign-up full, closed, waiting (390) | Waitlist, closed, waiting for approval | Edge states |
| P04 You are signed up (390) | What happens next, get BLUFOR Tracking | Handoff |
| P05 / P06 My assignment (390, 1440) | Unit card, countdown, "Before the event" checklist, nets, squad, announcements | §5 Player workflow |
| P07 Profile and loadout | Shared profile; per-event loadout vs field limits | Brief: profile/loadout |
| P08 Request a squad change (390) | Request + pending state | §5 Roster change workflow |

### 07 · Go live (handoff to Tracking)
| Board | What it shows | Covers |
|---|---|---|
| G01 Check and preview | Required vs recommended; exactly what Tracking gets and what stays | Handoff |
| G02 Confirm | Schedule go-live; offline-map download reminder; after-go-live rule | Handoff, offline line |
| G03 Live | Join links and gate QR per faction, players joined, pending updates, download reminder | Handoff |
| G04 Some parts failed | Per-part result, retry only the failed parts | Error state |
| G05 Check-in on game day | At the gate / not here / no-show, read back from Tracking | Brief: check-in; PRs #738, #742, #743, #747 (kiosk/QR/offline queue belong in Tracking) |
| G06 Send update to Tracking | Pick which changes to send | Handoff after go-live |
| G07 Tracking web: planned in Planning | Banner + who owns what | Tracking-side indicator |
| G08 Tracking iOS: game from Planning | Game detail with squad, orders, download, Open in Planning | Tracking-side indicator |
| G09 Handoff map | Planning object → Tracking object → FieldCoord.Api call | Handoff spec |

### 08 · Settings + states
| Board | What it shows | Covers |
|---|---|---|
| S01 Account | Shared account, sessions in both products, delete with owned events | §9 |
| S02 Plan and billing | Free during beta, usage; billing itself not designed | milsim-site "paid plans coming soon" |
| S03 Event team and permissions | Organizer (owner), co-organizer, faction leaders, marshal; role matrix | §9 Roles/Permissions, PRs #431, #434, #439 (EventOwner) |
| X01 Offline + unsaved changes | Online-only banner, Publish disabled, leave-without-saving dialog | Planning is online-only |

## 3. Current app inventory (what exists vs designed)

The deployed front end (https://green-forest-02e38090f.6.azurestaticapps.net, title "Rally Point Zero") shows only the
sign-in pages without an account; screenshots in [current-app/](current-app/). The API
(milsim-api.lemoncoast-c5ba2dd3.eastus.azurecontainerapps.io) answers 404 on `/`, `/health` and `/api/health`, and 401
on `/api/events` without a token: it is up. No data was created.

| Route (web/src/main.tsx) | Exists today | Designed as |
|---|---|---|
| `/auth/login`, `/auth/magic-link(/confirm)`, `/auth/forgot-password`, `/auth/reset-password` | Card forms; no sign-up link | A01–A04 (shared BLUFOR account; magic link dropped, see Q4) |
| `/dashboard` | "Your Events" list, New Event dialog; no error state | O01–O05 |
| `/events` | List + Duplicate; nothing links to it | merged into O01; C06 |
| `/events/:id` | Header, 3 summary cards, inline edit, Commander Controls panel (Publish, Import, Hierarchy, Requests, Notifications, Player View) | E01, E02 |
| `/events/:id/player` | Tab shell: Overview (countdown, My Assignment, previews), Roster, Briefing, Maps, Change Request | P05, P06, B02, B03, MP3, P08 |
| `/events/:id/briefing` | Markdown sections, drag reorder, attachments, player preview | B01–B04 |
| `/events/:id/maps` | External links + file upload (R2), player preview; no empty state | MP1–MP3 (adds AO/POIs/zoom range for Tracking) |
| `/events/:id/roster` | Faction roster accordion, search | R01, R06, H03 |
| `/events/:id/notifications` | Subject + body blast, history; send errors never shown | CM1 |
| `/events/:id/change-requests` | Approve (platoon/squad selects) / deny dialogs | R05 |
| `/events/:id/hierarchy` | Platoon/squad create, assignment popovers, bulk assign (746-line file) | H01, H02 |
| `/events/:id/roster/import` | CSV dropzone, validation summary, errors table; success state unreachable | R03, R04 |
| `/profile` | Read-only email, callsign, role | P07, S01 |
| — (EventFrequencies component exists, unused; API has frequencies per faction/platoon/squad) | | CM2 |
| — (no public sign-up, no multiple factions per event, no check-in, no loadout, no billing in the data model) | | P01–P04, E04, C02, G05, P07, S02 |

Styling today: Tailwind v4 + shadcn, with the RP0 soft-modern tokens in `web/src/index.css` (DM Sans/DM Mono, sage green,
light/dark via `useTheme`), plus many hardcoded colors (orange-500, amber-600 …). The designs replace this with the
BLUFOR tokens (DS1).

## 4. What changed from RP0's "soft modern" direction

Verdict: coherent but narrow (one player dashboard), too small (8–9 px labels), and the mock has an invalid color
(`#9999911`, 3 rules). Per Hex's family decision it is replaced by the BLUFOR system. **Kept:** unit card, countdown,
pre-op checklist (now ends with the Tracking download), mono for tactical data, a light set (print only). **Dropped:**
DM Sans/DM Mono, sage-green primary, amber accent, 8–9 px type, 0.5 px borders, 52 px icon-only rail, Mark Ready
button, pulsing Live dot in the header, daisyUI theme. Details on DS3.

## 5. Own adversarial pass (done before this PR; an independent review follows)

Walked every path as organizer, faction leader, platoon/squad leader, player, signed-out visitor and Tracking user.
Fixed in the boards:

- Go-live readiness said a radio conflict was **required** on E01 but **recommended** on G01 → one rule everywhere:
  required = details, a faction leader, AO; the rest recommended (E01, E02, O01, O03, G01).
- The handoff assumed Tracking has teams; it does not (`UnitKind` = Platoon | Squad) → one Tracking game per faction,
  join link and gate QR per faction (G01, G03, G04, G07, G08, G09).
- "Checked in" meant "joined Tracking", but players join at home the night before to download the map → check-in is
  now a gate scan on game day, separate from joining (G05; needs an API addition, Q7).
- MP3 told players to "Open in Tracking" before the game existed → "Get BLUFOR Tracking", game opens at go-live.
- Data drift across boards: VIPER role, a duplicate GHOST callsign in two factions, the conflict frequency (152.500 vs
  149.000), the Red Cell leader → made consistent.
- Squad leaders got the player menu (no unit structure) → leaders get Factions & units, view only.
- Sidebar had a Registration page with no board → E04 added. Header "Templates" had no page → removed (templates live
  in O02 and C06).
- Board names with "/" were turned into Penpot paths ("1 / 4") and duplicated on rebuild → names use "of".
- Overflow/clipping fixed on R01 (account chip), B01 (settings column), G03 (gate text), H01 (drag ghost over a count),
  MP2 (zoom labels), P06 (undone items looked failed).

Known gaps, not drawn: notifications (bell), forgot-password flow (reuse Tracking 1.0.3 H10e), go-live on a phone
(same steps stacked), announcement send failure state, event settings tabs other than Team, organizer view of a
player's loadout at chrono, light theme beyond print.

## 6. Open questions for Hex

1. **URL.** Planning at `blufor.hexception.com/plan` is a placeholder. Subdomain (`plan.blufor…`) or path?
2. **Repo name.** Keep `erichexter/milsim-planning` or rename to `blufor-planning` (and the Azure resources)?
3. **One game per faction** in Tracking (the default drawn), or add a Faction level to Tracking so one game holds both
   sides? Marshals need to see both sides either way.
4. **Magic link.** RP0 has it; Tracking's `/auth/enter` does not. Drop it (drawn) or add it to the shared account?
5. **Who owns the roster after go-live?** Drawn: Planning changes wait for "Send update"; field moves made in Tracking
   stay in Tracking and show in Planning as "changed in Tracking" (G07). Confirm.
6. **Map editing in two places.** Drawn: Planning uses the same editor component as Tracking web. Is reuse realistic,
   or should Planning link out to the Tracking editor? Also note REQUIREMENTS §12 lists "interactive mapping" as out of
   scope for v1.
7. **Tracking API additions** the handoff needs: a planning link on the game (`planningEventId` + URL), a gate-scan
   (check-in) record distinct from joining, and optionally "map downloaded" per member (G03 says Planning cannot see it).
8. **Public sign-up** replaces "registration stays external" (REQUIREMENTS §11). Keep both (drawn: sign-up link + CSV,
   joined by email)? Payment stays on the ticket site in v1 (drawn).
9. **Billing.** Free during beta (drawn). Plans, prices, who pays (organizer or field), and whether Tracking is
   included are undecided.
10. **Light theme.** Drawn only for print (B04). Ship a light theme for the web app or stay dark like Tracking?
11. **OPFOR visibility.** May BLUFOR players see the Red Cell roster (names, callsigns)? Drawn as an event setting.
12. **Loadout and field limits.** Is a per-event loadout declaration wanted, and should chrono results be recorded?
13. **Briefing display channel** (#794 epic, #806/#808: stable QR to a briefing "channel" for a screen) is not drawn;
    is that still wanted, and does it belong to Planning (online) or Tracking?
14. **Radio bands.** Issues #901 validate against NATO VHF/UHF; airsoft groups mostly use FRS/GMRS/PMR446 or licensed
    VHF. Which bands should the check allow by default?
15. **Stale PRs.** 12 open PRs from April (frequency audit log, kiosk check-in, briefing channel, EventOwner). Close,
    or rebase onto the new design?
