# BLUFOR Planning: build plan (2026-12)

Hex, 2026-12-05: "i want to move in to the blufor plan." The screens are done and reviewed (this folder:
[README.md](README.md), [ADVERSARIAL-REVIEW.md](ADVERSARIAL-REVIEW.md), [boards/](boards/), PR #969). This document turns
them into a build plan Hex can approve. It is a plan only: no app code, deploys, deletions, closes or merges were done
to write it.

Paths: `PL/` = this repo's `milsim-platform/src/MilsimPlanning.Api/`, `web/` = this repo's web app. `TR/` =
`erichexter/airsoft-app/services/FieldCoord.Api/` at `ce2853d` (2026-12-04), `TRW/` = `airsoft-app/apps/web/src/`,
`TRD/` = `airsoft-app/deploy/`.

## 0. Summary

| Decision | Recommendation | Why, in one line |
|---|---|---|
| Architecture | **Keep Planning's own ASP.NET API and its own database. BLUFOR Tracking is the identity provider.** | Planning releases never restart or migrate the live Tracking server, and the handoff uses only Tracking's public API, which the contract tests already guard. |
| Hosting | **wolf-prime, behind the existing `blufor-prod` Cloudflare tunnel, at `blufor.hexception.com/plan`.** | Same origin is required for one session (Q1). Azure cannot serve a path on a host that the wolf-prime tunnel owns. |
| Auth | **Tracking's bearer and refresh tokens, shared in same-origin `localStorage`. The Planning API checks each token against a new Tracking `GET /auth/me` (cached 60 s).** | No second login, no cookie change in the live Tracking auth pipeline, and deleted accounts stop working in Planning too. |

**Reworked 2026-12-05 for the faction leader** (README "Who plans"). Hex: "the plan my side is the primary use case.
it's easier for a faction leader to pick a system then convert a whole event." The root of Planning is a **faction
plan** (one side at one event), and one faction leader alone must get full value: no promoter, no other side, no
event organizer on BLUFOR. Path B (a small field's once-a-year event) and a promoter listing come after the beta.

Milestones: M0 foundations, then **M1 Plan my side, complete and shippable** (faction workspace, recruiting and
import, units, briefing, side map, Send to Tracking for one side), then **a beta with one real faction**, then M2
comms and after-send updates, then M3 path B (small-field annual event), then M4 an optional promoter listing. Rough
total: 14 to 17 build weeks to the beta. The Tracking track (T1 server and iOS/Android 1.0.4) starts in the middle of
M1, because app review sets the critical path.

Decisions already made and not reopened here: Planning is online only; one BLUFOR account; Planning lives at
`blufor.hexception.com/plan` (same origin as Tracking); one Tracking game per side, created and owned by that side's
faction leader (path B: the organizer owns both side games); the other side is only a name in path A; legal
radio channels; "Free during beta"; loadout and chrono are deferred; offline briefing reaches players through a NEW Tracking "Event briefing".

---

## 1. Architecture

### 1.1 The two options

| | A. Own Planning API and database, Tracking is the identity provider (**recommended**) | B. Planning as a module inside FieldCoord.Api |
|---|---|---|
| One account, one session at the same origin | Yes. Planning reads the same `localStorage` token as Tracking web and validates it through Tracking (section 3). One small new Tracking route (`GET /auth/me`). | Yes, with no extra work. This is B's main advantage. |
| Databases | Two: Tracking's `fieldcoord-pg2` stays untouched. Planning gets its own database. Planning stores Tracking ids (user Guid, game Guid, unit wire id) as plain values, with no cross-database foreign keys. | One. Planning tables join the 28-migration Tracking chain (`TR/Migrations/`), which is applied by hand with backup → idempotent script → review → apply (`TRD/README.md:101-110`). |
| Deploy risk to live Tracking | **None for Planning-only work.** Planning has its own process, port, systemd unit and release folder. Tracking changes are only the additive items in section 4, shipped with Tracking's existing rules. | **High.** Every Planning release goes through `TRD/publish.sh`, which restarts `fieldcoord-api` and `fieldcoord-gateway` (`TRD/publish.sh:32-42`). A Planning bug or migration can take down game-day Tracking. There is no staging server. |
| Load | Planning's peak (sign-up opens, 300 to 800 emails, REQUIREMENTS.md:288-299) stays in its own process. | Sign-up peaks and email batches share the process with live games and websockets. |
| Reuse of milsim-platform code | Most services, entities and tests carry over in their current controller/service shape (table 1.2). The auth layer is replaced in both options. | Everything must be ported to Minimal APIs, `FieldCoordDb` (`TR/FieldCoordDb.cs:8`, `IdentityDbContext<AppUser, AppRole, Guid>`) and Tracking's access tables (`TR/EventAccess.cs:73-125`). In practice a rewrite. |
| Test suites | Planning keeps its 124 integration tests (Testcontainers Postgres, `PL/../MilsimPlanning.Api.Tests/Fixtures/PostgreSqlFixture.cs:6-8`). Tracking's 434 API tests and 16 `OldClientContractTests` keep guarding Tracking. | Planning tests move into `FieldCoord.Api.Tests` (`ApiFactory.cs:4-23`) and slow every Tracking server build. |
| Handoff boundary | Planning calls Tracking's public API like any client, so the G09 handoff table is the real contract. | Planning could write Tracking tables directly. That is fast, but it skips the access rules and the contract tests. |
| Cost | One more systemd service and one more Postgres container on wolf-prime (about 0.5 GB RAM). | None. |

**Recommendation: A.** B makes the session trivial, but A gets the same session with one small additive route, and
it keeps every Planning release away from the server players use on game day. That weighs more than one saved
database.

### 1.2 What carries over from milsim-platform

The existing code is about 1,770 lines of services (`PL/Services/*.cs`) with 124 `[Fact]` tests and 17 vitest files.
It was built for one faction per event and global roles, so the data model and the auth layer change. The verdicts:

| Part | Where | Verdict |
|---|---|---|
| Event | `PL/Data/Entities/Event.cs:5` (dates are `DateOnly?`, status Draft/Published) | **Adapt.** In path A the event facts (name, start, end, IANA zone, field, optional event site) live on the faction plan, typed in by the leader (C01). Path B later adds `FieldEvent` (a field's annual event: two plans, one sign-up, gate) and `Field` (map and rules saved with the field, K01). A promoter `Listing` is later still and optional. |
| Faction | `PL/Data/Entities/Faction.cs:3`; 1:1 with Event at `PL/Data/AppDbContext.cs:68-72` | **Adapt into `FactionPlan`, the root aggregate** (C01–C04): side name, short name, color, own cap, waitlist and approval settings, join-link token, state through "In Tracking", Tracking game id. `CommanderId` becomes the owner in `FactionStaff`. The old 1:1 Event–Faction model is already close to this. |
| Platoon, Squad | `PL/Data/Entities/Platoon.cs:3`, `Squad.cs:3` | **Reuse.** Frequency columns move to the radio plan. Store the Tracking unit wire id after sending. |
| EventPlayer (roster) | `PL/Data/Entities/EventPlayer.cs:3`; unique (event, email) at `AppDbContext.cs:76` | **Reuse and extend, keyed by faction plan:** unique (plan, email), club, join status (joined, waitlist, offered, gave up, waiting for staff), callsign unique per plan (M13), Tracking member wire id. |
| EventMembership | `PL/Data/Entities/EventMembership.cs:3` | **Adapt into `FactionStaff`** (faction leader = owner, faction staff) per plan. Path B later adds the field\'s organizers. Unit leader roles come from the units. All permissions from these (S03). |
| InfoSection + attachments | `PL/Data/Entities/InfoSection.cs:3`, `InfoSectionAttachment.cs:3`; `PL/Services/ContentService.cs:38-191` | **Reuse.** Add side audience, leaders-only flag and the "In the Event briefing" toggle (B01). |
| MapResource | `PL/Data/Entities/MapResource.cs:3`; `PL/Services/MapResourceService.cs:35-173` | **Adapt** for files (MP1). AO, grid, base layer, points and zones are new tables shaped like Tracking's (`TR/AoConfigEndpoints.cs:24-38`, `TR/Gameplan.cs:9,192`). |
| CSV import | `PL/Services/RosterService.cs:29` (validate), `:120` (commit); CsvHelper | **Reuse.** Add column matching (R03), club and side columns, per-side callsign check, "add N, update M" counts (R04). |
| Hierarchy builder | `PL/Services/HierarchyService.cs:25-224` | **Reuse the logic.** Replace the copied `AssertCommanderAccess` (`HierarchyService.cs:284`, also in `EventService.cs:195`, `FrequencyService.cs:157`, `MapResourceService.cs:183`, `ContentService.cs:206`) with one per-event policy. |
| Change requests | `PL/Controllers/RosterChangeRequestsController.cs:34-196` | **Reuse, move into a service** (14 direct DB calls sit in the controller today). |
| Event duplication | `PL/Services/EventService.cs:125` | **Reuse as "copy from a past plan" (C06) and fix:** today it adds no membership for the copy, so the owner is locked out of the new one. |
| File storage | `PL/Services/FileService.cs:38,62` (R2), `PL/Services/LocalFileService.cs:8` | **Reuse `LocalFileService`** on wolf-prime disk, backed up with the database. R2 stays possible later. |
| Email | `PL/Infrastructure/BackgroundJobs/NotificationWorker.cs:92,133,153` (Resend, batches of 100) | **Reuse the worker.** `PL/Services/EmailService.cs:11` only writes a log line today, so invites and resets have never been sent. Replace it with Resend. |
| Notification blast | `PL/Controllers/NotificationBlastsController.cs:27` | **Reuse** for CM1, moved into a service. |
| Frequencies | `PL/Services/FrequencyService.cs:22-140`; columns on Faction/Platoon/Squad | **Drop.** CM2 is a new radio plan with legal channel lists by region (Q14). |
| Identity, JWT, magic link, roles | `PL/Program.cs:26-68`, `PL/Services/AuthService.cs:56` (HS256, 7 days), `PL/Services/MagicLinkService.cs:32,68`, `PL/Domain/AppRoles.cs:3-18`, `PL/Data/ProductionSeedService.cs:16` | **Drop.** Tracking is the identity provider (section 3). The roles are global today (one Identity role in the token, checked by `PL/Authorization/Handlers/MinimumRoleHandler.cs:15`), so one person cannot lead one event and play in another. |
| ScopeGuard | `PL/Authorization/ScopeGuard.cs:19` | **Replace** with the per-event policy. `PL/Controllers/RosterController.cs:16` has no event check at all today. |
| Test fixtures | `.../Tests/Fixtures/PostgreSqlFixture.cs`, `IntegrationTestAuthHandler.cs:10` | **Reuse.** Change the injected claims to a Tracking user id. Auth (11), Authorization (12) and Frequencies (16) tests are rewritten; the other 85 are adapted. |
| Web app | React 19.2, Vite 8, React Router 7, TanStack Query 5, shadcn + Tailwind 4 (`web/package.json`); routes at `web/src/main.tsx:29-73` | **Keep the stack, redo the screens** to the boards and DS1/DS2 tokens. Token storage moves from `milsim_token` (`web/src/lib/auth.ts:1`) to the shared session (section 3). |
| Invite routes | Emails link to `/invite` (`PL/Services/RosterService.cs:235`) and `/auth/activate` (`PL/Services/AuthService.cs:111`). Neither route exists in `web/src/main.tsx`. | **Drop.** Sign-up (P01–P02a) and staff invites (A05) replace them. |

There is no production data to carry over: the Azure front end shows only sign-in pages (README section 6) and the
old accounts hold passwords that cannot move into Tracking. **Planning starts with an empty database.** A `pg_dump` of
the Neon database goes to the NAS before anyone deletes Azure resources.

---

## 2. Hosting

**Recommendation: wolf-prime, behind the same Cloudflare tunnel.** Q1 requires `blufor.hexception.com/plan`. That host
is served by the `blufor-prod` tunnel on wolf-prime (`TRD/cloudflare/setup-tunnel.sh:56-64`), so Planning must sit
behind it too. Azure could only serve Planning on a different origin, which breaks the shared session.

### 2.1 Layout on wolf-prime

| Piece | Value |
|---|---|
| Process | `planning-api.service` (systemd), ASP.NET on `127.0.0.1:5186` (free on 2026-12-05). One process serves the SPA and the API. `UsePathBase("/plan")`; API under `/plan/api`; SPA fallback for other `/plan/*` paths. `MemoryMax=1G`. |
| Database | New container `planning-pg` (postgres:17), `127.0.0.1:5436`, its own volume and login. Not inside `fieldcoord-pg2`, so Tracking backups, restores and migrations stay separate. |
| Files | `~/deploy/planning/state/files` via `LocalFileService`. Nightly backup of files and `pg_dump` to the NAS. |
| Email | Resend, with the same account and sending domain Tracking uses (`TRD/README.md:66-80`). |
| Tunnel | One new ingress rule **above** the catch-all: `{hostname: "blufor.hexception.com", path: "^/plan(/\|$)", service: "http://localhost:5186"}`. Today `/plan` falls through to the Tracking API and answers 404. |
| Releases | `deploy/publish.sh` in this repo, modeled on Tracking's: build from a clean `git archive`, versioned folders, `current`/`previous` symlinks, health check, `--rollback`. Migrations are applied by the script after a `pg_dump`, which is safe because only Planning uses this database. |
| Tracking calls | Server to server on `http://127.0.0.1:5199` (Tracking's `UsePathBase("/airsoft-api")` strips the prefix if present and does nothing if absent, `TR/Program.cs:140`). |

The tunnel config is replaced as a whole by a `PUT` (`setup-tunnel.sh:56-66`). The change script must first `GET` the
live config, add only the `/plan` rule, show the diff, and then test `/airsoft`, `/airsoft-gw`, `/join`, `/meta` and
`/plan` with curl right after. The old config is saved for rollback.

### 2.2 Azure

| Resource (DEPLOYMENT.md:37-94, provision.ps1:24-30) | What happens |
|---|---|
| GitHub workflow `deploy.yml` (ubuntu-latest, pushes to ACR, Container Apps and Static Web Apps) | Replaced in M0 by a self-hosted CI workflow. Nothing deploys to Azure after that. |
| Container App `milsim-api`, env `milsim-env` (scale 0–3) | Left alone. It scales to zero when idle. |
| Static Web App `milsim-web` (Free) | Left alone. Free tier. |
| ACR `milsimacr` (Basic) | Left alone. Basic ACR bills daily (about $5 a month at list price), which DEPLOYMENT.md:5-14 leaves out. |
| Neon Postgres (free tier) | Left alone. Archive it to the NAS before any deletion. |
| Service principal `milsim-deploy`, GitHub secrets | Unused after M0. Removing them is part of Hex's deletion call. |

**Cost:** DEPLOYMENT.md estimates $1–3 a month. With ACR Basic the likely real figure is about $5–8 a month (an
estimate; I did not open the Azure bill). wolf-prime adds no new bill. The saving is small: the reason for the move is
the same origin, not cost. **Deleting the Azure resources is Hex's call** (question 4).

---

## 3. Auth

### 3.1 How a Planning session is made

Tracking sessions today: Identity bearer tokens (opaque Data Protection tickets, not JWTs; `TR/Program.cs:32-34,58-86`).
The access token lasts 1 hour and the refresh token 14 days (Identity defaults; `TR/RefreshTokenRotation.cs:28`).
Refresh tokens rotate, with a 120-second reuse grace (`TR/RefreshTokenRotation.cs:22-51`). Every request checks that
the account still exists (`TR/Program.cs:46-57`). Tracking web keeps only the access token, in
`localStorage['fc_token']` (`TRW/api.ts:3-5`), and drops the refresh token at sign-in (`TRW/pages/Login.tsx:14`).
There is no CORS and no cookie sign-in.

The flow:

1. The player or faction leader opens `/plan/`. Planning web reads `localStorage['fc_token']`. This is the same storage
   Tracking web writes, because `/plan` and `/airsoft` have the same origin. A signed-in Tracking user is already
   signed in to Planning.
2. With no token, Planning shows A01/A03. The form posts to `POST /airsoft-api/auth/enter` (`TR/AuthEnter.cs:26`),
   which signs in or creates the account in one call. Errors use its reasons (wrongPassword, lockedOut, notAllowed;
   `TR/AuthEnter.cs:16-20`) for A04.
3. The response's `accessToken`, `refreshToken` and expiry are saved as `fc_token`, `fc_refresh` and `fc_expires`.
4. Every Planning API call sends `Authorization: Bearer <fc_token>`. The Planning API's auth handler calls Tracking
   `GET /auth/me` (new, T0) with the same header. It caches the result for 60 seconds, keyed by a SHA-256 of the token.
   A 401 from Tracking is a 401 from Planning. The handler upserts a Planning `Account` row (Tracking user id, email,
   display name, last seen).
5. Refresh: a small shared session module (about 100 lines, the same file in both web apps) refreshes through
   `POST /airsoft-api/auth/refresh` at 80% of the token lifetime, or once after a 401. It uses `navigator.locks` so
   only one tab refreshes, and the `storage` event so other tabs and the other app pick up the new token. The 120 s
   reuse grace covers the rare race.
6. Sign out clears the three keys, which signs the user out of both products. That matches "one session". Tracking
   has no server sign-out (tokens are stateless). Account deletion already turns tokens into 401s.
7. **Send to Tracking** must run when nobody is signed in (scheduled send, G02b; retries, G04). On the first send the
   Planning API creates a Tracking personal API token for **the faction leader** with `POST /auth/tokens`, scope
   `write` (`TR/ApiTokens.cs:124-145`), named "BLUFOR Planning: <side> · <event>". It is stored encrypted with Data
   Protection, used only for that plan's sends, and revoked when the game ends. `POST /events` with that token makes
   the faction leader the game's owner and FactionLeader (`TR/Program.cs:251-300`, checked 2026-12-05), so Tracking's
   own checks apply unchanged (`TR/EventAccess.cs:178-240`). Faction staff send updates with their own session; only
   the owner's token runs scheduled sends. Path B: the organizer's token, once per side.

**Why not cookies:** Tracking issues bearer tokens only. Cookie sign-in would change the live server's auth pipeline
and bring CSRF handling, for no gain at one origin. **The cost of sharing `localStorage`:** an XSS hole in either web
app exposes the session for both. Mitigations, as M0 gates: a strict CSP (`script-src 'self'`, no inline scripts) on
`/plan` and `/airsoft`, Markdown rendered without raw HTML (the react-markdown default; never add `rehype-raw`), no
third-party scripts, and a dependency audit in CI.

### 3.2 Roles

Planning permissions come from `FactionStaff`, the units and the roster, per faction plan (S03). They are never read
back from Tracking ranks. Tracking member roles are written by Send to Tracking, one way, into the side's game.

| Planning role (S03) | Planning permissions (S03 matrix) | Tracking member role in the side's game (`TR/VisibilityCore.cs:13`) |
|---|---|---|
| Faction leader (owner of the plan) | Everything for the side, including the first send, withdraw and delete | Game owner (`Event.OwnerId`, `TR/Domain.cs:44`) and FactionLeader |
| Faction staff | Same as the leader, except the first send, withdraw and delete | FactionLeader |
| Platoon leader | View the side; own unit's emails | PlatoonLeader |
| Squad leader | View the side; own unit's emails | SquadLeader |
| Player | View the side; own nets; own assignment | Soldier |
| Field organizer (path B, after the beta) | Faction leader of both sides of the field's event, plus the event page and gate (K02, K04) | Owner and FactionLeader in both side games |

Tracking ranks above Soldier can invite (`TR/MemberCapabilities.cs:39`). `CanAdminEvent` is FactionLeader and above
(`TR/MemberCapabilities.cs:56`), which includes Marshal. That is why marshals and staff can move players on game day
(`PUT …/members/{w}/unit`, gated at `TR/EventAccess.cs:73-125`).

---

## 4. Tracking API additions

All of them follow Tracking's approved rules in `airsoft-app/design/1.0.3/API-COMPAT-PLAN.md` (rules 1–7): additive
only, existing routes keep their meaning, absent fields reproduce today's behavior, readable `error` plus a machine
`reason`, a feature name in `/meta` (`TR/ApiMeta.cs:18-57`), contract tests, and server before apps. Every migration
adds new tables or nullable columns only, applied with the backup → idempotent script → review → apply procedure.
Rollback is the previous API release, which ignores the extra columns.

New app builds read `/meta` and hide a feature the server lacks (iOS `HomeAPI.swift:363`, Android
`ServerCapabilities.kt:104`). The 1.0.1–1.0.3 apps never see the new features, and nothing they call changes.

**Contract-test rule for every item:** extend `OldClientContractTests.cs` (16 tests today) so that each recorded iOS
and Android request still gets the same status and the fields those apps read. Where the item touches a shape the
old apps read, the test replays the old request against a game that **uses** the new feature (a game with a briefing,
an end time, a Planning link, a renamed unit) and asserts that the old fields are unchanged.

| # | Addition | Endpoint and entity shape | `/meta` feature | Migration | Contract tests to add | Client work |
|---|---|---|---|---|---|---|
| T0 | **Who am I** (needed by section 3; not in the README list) | `GET /auth/me` → `{ userId, email, displayName }` (`AppUser.DisplayName`, `TR/Domain.cs:12`). Bearer or API token. Rate-limited like login. | `auth.me` | None | None needed (new route). One test that an API token and a deleted account give 401. | Tracking web: keep the refresh token (`TRW/pages/Login.tsx:14`) and use the shared session module. |
| T1 | **Event briefing** (blocks the handoff) | Tables `EventBriefingVersion` (Id, EventId, Version, PublishedAt, PublishedByUserId), `EventBriefingSection` (VersionId, Order, Title ≤ 200, BodyMarkdown ≤ 50,000, Audience `all\|leaders`), `EventBriefingFile` (Id, VersionId, Name, ContentType, SizeBytes, Sha256, StoragePath). `POST /events/{id}/briefing/files` (multipart, 25 MB per file, 150 MB per version); `PUT /events/{id}/briefing` (sections + file ids; always makes a new immutable version); `GET /events/{id}/briefing` (members; `leaders` sections only for SquadLeader and above, filtered on the server); `GET /events/{id}/briefing/files/{fileId}` (members; `ETag` = Sha256); `GET /events/{id}/briefing/version` (cheap check). Writes are added to the `NeedsAdmin` list (`TR/EventAccess.cs:73-125`). No acknowledgement and no link to orders. **No new gateway wire message in v1**: apps check the version when the game opens and when the map pack downloads. | `events.briefing` | 3 new tables | Old `GET /events/{id}`, `/events/mine` and orders requests against a game with a briefing: unchanged fields, and **no new order appears** (the briefing must never show up as an order in old apps). Publishing a briefing sends no gateway push. | **iOS and Android 1.0.4:** "Event briefing" row on the game screen (G08), a read-only reader with Markdown and files (G11), cached to disk with the map pack and readable offline. **Web:** read-only Briefing tab in `TRW/pages/EventLayout.tsx`. **Planning:** sends the version and shows its number. |
| T2 | **End time and time zone** (wanted; no longer blocking after the faction-led rework: without it the end time stays in Planning) | `Event.EndsAt` (DateTimeOffset?), `Event.TimeZone` (IANA id, ≤ 64, checked with `TimeZoneInfo.TryFindSystemTimeZoneById`). Optional on `POST /events` (record `CreateEvent`, `TR/Program.cs:997`) and on the edit (`EditEvent`, `TR/EventLifecycleEndpoints.cs:200`): **absent means unchanged** on edit. Returned by `Detail` (`TR/Program.cs:820`) and `/events/mine`. 400 + `reason` `endsBeforeStart` or `badTimeZone`. Invite-code expiry stays at start + 24 h (`TR/JoinCodes.cs:123-132`). | `events.endsAtTimeZone` | 2 nullable columns | Old iOS/Android `POST /events` and `PUT /events/{id}` without the fields: same status, and an existing `EndsAt` is not cleared. Old `Detail` decoding works when the fields are set. | iOS, Android, web: show start–end in the event's zone on the game card. Small. |
| T3 | **Planning link** (wanted; no longer blocking) | `Event.PlanningEventId` (Guid?, the faction plan), `Event.PlanningUrl` (accepted only if it starts with `https://blufor.hexception.com/plan/`, so it cannot become a phishing link), `Event.PlanningSide` (≤ 64), `Event.PlanningEventName` (≤ 200). Optional on create and edit; returned by `Detail` and `/events/mine`. | `events.planningLink` | 4 nullable columns | Same as T2, for create, edit and `/events/mine` with a linked game. | Web: "Planned in BLUFOR Planning" banner and ownership card (G07). iOS and Android 1.0.4: the same on the game screen (G08). |
| T4 | **Gate record** (path B only, after the beta and only if wanted: in path A the gate is the event's) | Table `GateScan` (Id, EventId, MemberId, ScannedAt, ScannedByUserId, Source `manual\|qr`). `POST /events/{id}/members/{wireId}/gate-scan`, `DELETE` the latest for an undo (NeedsAdmin, so marshals can do it). Roster read adds `gateScannedAt` beside `signedUp` and `checkedIn` (`TR/Program.cs:925-926`). Separate from joining and from `checkedIn`. | `members.gateScan` | 1 new table | Old roster requests: same fields; a scanned member still reads correctly. | v1: a marshal marks "At the gate" on Tracking web's roster and in the apps' roster. A QR scan flow can come later. Planning G05 reads `gateScannedAt`. |
| T5 | **Unit rename** (M2) | `PUT /events/{id}/units/{unitWireId}` `{ name }` (NeedsAdmin), next to create and list (`TR/CommandEndpoints.cs:21,54`). Same name rules as create. Pushes the changed unit like create does. | `units.rename` | None | Old `GET /events/{id}/units` after a rename: same shape, new name. | None needed in the apps (they reread units). Web editor gets a rename action. Planning G06 stops greying out renames when the feature is present. |
| T6 | **Event grouping in the game switcher** (path B, M3: in path A a leader has one game per event) | Server: nothing beyond T3 (`planningEventId`, `planningEventName`, `planningSide` in `/events/mine`). | uses `events.planningLink` | None | Covered by T3. | iOS 1.0.4 `GameSwitcherViews.swift:10` and Android 1.0.4: group the switcher by `planningEventId` under the event name, with the side as the row label (G10). |
| T7 | **Help page** "Download the map before you go" | Static page in Tracking web at `/airsoft/help/download-map`, linked from the first order (G02). | None | None | None | Web only. |
| T8 | **Family tokens in Tracking web** | Button fill #2F6BEB, link #6B9BFF, control border #636B7E, Inter (DS1, M16). | None | None | None | Web CSS; screenshots of every Tracking web page before and after. |
| T9 | **Shared map editor package** (M2) | Move `TRW/pages/Editor.tsx` (1,050 lines) and `TRW/pages/BaseLayerPanel.tsx` (313 lines) into `airsoft-app/packages/map-editor` with a storage adapter interface (load and save AO, grid, base layer, points, zones). Tracking web uses a Tracking adapter; Planning uses a Planning adapter. Published from airsoft-app CI as a private package; Planning pins an exact version. | None | None | Tracking web editor tests must pass unchanged after the move. | Peer dependencies must cover React 18 (Tracking web) and 19 (Planning web), or Tracking web moves to React 19 first. One MapLibre version for both. |
| T10 | **Product switcher in the Tracking web header** | Merge the two header copies (`TRW/pages/EventLayout.tsx:30-34` and `TRW/App.tsx:23-25`) into one component with "Planning · Tracking". | None | None | None | Web only. |

**Release order, by what one faction leader needs first:** T0 (M0) → T9 map editor package (M1, for the side map) →
T1 Event briefing server (M1, the only blocker of the handoff; iOS/Android 1.0.4 submitted mid-M1) → T7 help page →
T3 Planning link → T2 end time and zone → T8 and T10 family look (all M1) → T5 unit rename (M2) → T6 switcher grouping
and, if wanted, T4 gate record (M3, path B).

**Re-check after the rework (2026-12-05):** path A adds no Tracking work. A faction leader creating and owning their
own game is today's behavior (`TR/Program.cs:251-300`: any signed-in user, auto-enrolled as owner and FactionLeader).
Only T1 blocks the handoff. T2 and T3 are wanted, not blocking. T4 and T6 serve path B only.

**Not in v1** (README section 4 "optional"): a "map downloaded" report per member, join codes above 300 uses
(`TR/JoinCodes.cs:111-112`; per-platoon codes cover big sides), and a callsign uniqueness index in Tracking (Planning
checks per side before sending).

**Players on old apps:** 1.0.1–1.0.3 never show the Event briefing. The first order (G02) therefore says "Update
BLUFOR to read the event briefing offline". The A4 print briefing (B04) is attached to the Planning announcement, and
G01 lists how many rostered players last used an old build (from Tracking's `ClientTraffic` data, if exposed later).

---

## 5. Open PRs and issues

Counted on 2026-12-05 with `gh pr list` and `gh issue list --limit 200`: **13 open PRs** (12 stale plus this design
PR #969) and **42 open issues**, not 30. This is a list only. Hex or I act on it after approval.

### 5.1 PRs

Every stale PR targets `master` at the old one-faction model and dates from April 2026. None is kept as is. Q15 says to
close the UI PRs with a link to the design and to salvage server logic only if it passes review.

| PR | Title (short) | Action | Reason |
|---|---|---|---|
| #969 | Design: BLUFOR Planning 2026-12 screen set | **Keep** (merge after approval) | The design and this plan. |
| #951 | Frequency assignment audit log (+8,220, 32 files) | **Close as superseded** | CM2 has a change log by side on a new radio plan. Salvage `AuditLogService` as a pattern in M2 only if it passes review. Also carries e2e test results and wiki screenshots. |
| #926 | Radio Channel Frequency Management, Milestone 74 (+15,784, 84 files) | **Close as superseded** | Built on NATO VHF/UHF validation; CM2 uses legal FRS/GMRS/MURS/PMR446 lists by region (Q14). The conflict-detection idea is redrawn in CM2. |
| #811 | Drag-and-drop map image upload (stacked on #809's branch) | **Close as superseded** | MP1/B01 file handling and the Event briefing replace it. |
| #809 | Admin dashboard: channel list and preview (stacked on #807) | **Close as superseded** | The briefing display channel is a Tracking screen if wanted (README Q13, open question 6). |
| #807 | Briefing channel with stable identifier | **Close as superseded** | Same as #809. |
| #747 | "[#726] offline queue & sync" (branch `feature/739-qr-validation`) | **Close as superseded** | Planning is online only (Q13). Check-in belongs to Tracking (G05, T4). Title and branch do not match. |
| #743 | Offline sync endpoint for QR check-in (#729) | **Close as superseded** | Same as #747; overlaps #742 file for file. |
| #742 | Kiosk check-in endpoint | **Close as superseded** | Same as #747. |
| #738 | QrScanner component (+7,692, mostly a lockfile) | **Close as superseded** | Gate scanning is Tracking's (T4). |
| #439 | EventOwner role and authorization (+8) | **Close as superseded** | S03 folds EventOwner in as "Organizer (owner)" on the new per-event staff table (M0). |
| #434 | EventOwner role, level 5 | **Close as superseded** | Duplicate of #439 and #431; adds a sixth global role, which the per-event model removes. |
| #431 | EventOwner phase 1 and 2 backend (+831) | **Close as superseded** | Same. Salvage the member-role update and user-search endpoints into S03 in M1 only if they pass review. |

Rebase: none. Counts: **keep 1, rebase 0, close as superseded 12.**

### 5.2 Issues

All 42 are child tickets from the old agent pipeline (`[Dev]`, `[QA]`, `[CR]`) under stories #897–#903 (radio
channels, Milestone 74). **All seven parent stories are already closed.** 23 are marked done, 18 are marked
cancelled, and #943 is still marked in progress with its parent closed. Action for all 42: **close as superseded**,
with one comment linking this plan and CM2.

| Issue | Ticket | Parent (closed) | State label | Action |
|---|---|---|---|---|
| #968 | [CR] Review: frequency assignment audit log | #903 | done | Close: parent closed; CM2 replaces |
| #967 | [QA] Test: view frequency assignment audit log | #903 | done, in-progress | Close: same |
| #966 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #965 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #964 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #963 | [Dev] Implement: frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #962 | [QA] Test: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #961 | [QA] Test: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #960 | [QA] Test: audit log implementation | #903 | cancelled | Close: cancelled duplicate |
| #959 | [Dev] Implement: view frequency assignment audit log | #903 | done | Close: parent closed; CM2 replaces |
| #958 | [Dev] Implement audit log for frequency assignments | #903 | cancelled | Close: cancelled duplicate |
| #957 | [CR] Review audit log implementation | #903 | cancelled | Close: cancelled duplicate |
| #956 | [CR] Review: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #955 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #954 | [CR] Code review: audit log implementation | #903 | done | Close: parent closed; CM2 replaces |
| #953 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #952 | [CR] Review: Story 7 audit log | #903 | done | Close: parent closed; CM2 replaces |
| #950 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #949 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #948 | [Dev] Implement audit log view | #903 | cancelled | Close: cancelled duplicate |
| #947 | [Dev] Implement: view frequency assignment audit log | #903 | done | Close: parent closed; CM2 replaces |
| #946 | [Dev] Implement: view frequency assignment audit log | #903 | cancelled | Close: cancelled duplicate |
| #945 | [Dev] Implement: Story 7, audit log | #903 | cancelled | Close: cancelled duplicate |
| #944 | [Dev] Implement: Story 7 audit log | #903 | cancelled | Close: cancelled duplicate |
| #943 | [Dev] JSON export of channel-unit frequency mapping | #902 | in-progress | Close: parent closed; CM2 exports CHIRP CSV instead |
| #942 | [Dev] JSON export for frequency mappings | #902 | done, in-progress | Close: same |
| #941 | [Dev] Export channel-unit frequency mapping as JSON | #902 | done | Close: same |
| #940 | [QA] Validate frequency against NATO VHF/UHF ranges | #901 | done | Close: Q14 legal lists replace NATO ranges |
| #939 | [CR] Validate frequency against NATO VHF/UHF ranges | #901 | done | Close: same |
| #938 | [Dev] Validate frequency against NATO VHF/UHF ranges | #901 | done | Close: same |
| #937 | [QA] Frequency conflict detection | #900 | done, in-progress | Close: CM2 redraws conflicts by side |
| #936 | [CR] Frequency conflict detection | #900 | done | Close: same |
| #935 | [Dev] Detect and warn of frequency conflicts | #900 | done | Close: same |
| #934 | [QA] Story 3: alternate frequency per unit | #899 | done | Close: CM2 nets replace unit frequencies |
| #933 | [CR] Story 3: alternate frequency per unit | #899 | done | Close: same |
| #932 | [Dev] Story 3: alternate frequency per unit | #899 | done | Close: same |
| #931 | [QA] Story 2: primary frequency per unit | #898 | done | Close: same |
| #930 | [CR] Story 2: primary frequency per unit | #898 | done | Close: same |
| #929 | [Dev] Story 2: primary frequency per unit | #898 | done | Close: same |
| #928 | [QA] Create named radio channel scoped to operation | #897 | done | Close: CM2 replaces |
| #927 | [CR] Create named radio channel scoped to operation | #897 | done | Close: same |
| #925 | [Dev] Create named radio channel scoped to operation | #897 | done | Close: same |

Counts: **keep 0, close as superseded 42.** The `issue-handler.yml` workflow (it posts every issue event to an
external orchestrator) is disabled in M0 so closing these does not start agent runs.

---

## 6. Milestones

### 6.1 Overview

Board IDs are the files in [boards/](boards/). All 76 boards are placed. CV, DS3 and G09 are references, not screens.
G07, G08, G10 and G11 are built in airsoft-app.

| Milestone | Boards | Tracking work | Key acceptance tests | Effort |
|---|---|---|---|---|
| **M0** Foundations | DS1, DS2, A01, A02, A03, A04, X01, O04, O05, S01 (name and email) | T0; Tracking web keeps the refresh token; Tracking web CI | Signed in on `/airsoft` means signed in on `/plan`, and the reverse; refresh works across tabs and apps; `/plan` serves from wolf-prime with no change to any other path; CI green on the self-hosted runner | **L**, 2–3 weeks |
| **M1** Plan my side, complete and shippable | M01, M02, O01, O02, O03, C01–C06, E01–E04, R01–R04, R06, H01–H03, B01–B04, MP1–MP3, P01–P06, A05, S02, S03, S04 (before sending), X02, G01–G04, G09; Tracking boards G07, G08, G11 | T9, T1 (server + iOS/Android 1.0.4), T7, T3, T2, T8, T10 | One faction leader, with nobody else on BLUFOR, goes from "Plan my side" to a live Raven link in under 5 minutes, pastes a Discord form export, builds units, writes the OPORD, draws the AO, and sends Raven's game; a player joins by link, downloads the map and reads the briefing offline | **XL**, 10–12 weeks (internal stages below) |
| **Beta** One real faction | M0–M1 in production | Watch `ClientTraffic` for old builds | One real faction leader plans and sends a side end to end; a dated issue log; go/no-go review | Calendar: the side's recruiting window (about 4–6 weeks) |
| **M2** Comms and after-send | CM1, CM2, R05, P08, G05, G06, S04 (withdraw after sending) | T5 | Legal radio channels and CHIRP CSV; announcements with delivery results; change requests; game-day view matches Tracking's roster; a field move shows as a conflict; withdraw ends the game and deletes nothing | **M**, 2–3 weeks |
| **M3** Path B: small-field annual event | K01, K02, K03, K04, G10 | T6; T4 only if wanted | A field organizer copies last year's event in minutes (map and rules kept with the field), auto-balances two sides with friends together, checks players in and adds walk-ups at the gate, sends both games | **M**, 2–3 weeks, after the beta |
| **M4** Later: promoter listing (optional) | PR1 | None | A promoter lists a big event; a leader can start a plan from it; nothing in path A changes | **S**, 1 week, only if wanted |

Effort sizes are rough, for agent-driven work with Hex reviewing: S ≤ 1 week, M 1–3 weeks, L 2–4 weeks, XL 4+ weeks.
Path B reuses the faction tools from M1 and must not change any path A screen.

### 6.2 Gates for every milestone

| Gate | Planning (this repo) | Tracking (airsoft-app) |
|---|---|---|
| CI | New workflow on a new self-hosted runner, labels `[self-hosted, Linux, X64, wolf-prime]` (there is no runner for this repo on wolf-prime yet): `dotnet test` (Testcontainers Postgres on random ports), vitest, `pnpm build`, Playwright. No `pkill`, no fixed ports, never ports 5180/5186/5199/5200 (the runner shares the box with live services). | `services.yml` (self-hosted, already runs `Api.Tests` with `OldClientContractTests`); `android.yml`; `ios.yml`; plus a **new web job** (`apps/web` has no CI today): vitest and build. |
| Screenshots | Playwright against a seeded fixture (the README's one fixture: `PLAYERS`, `BRIEF`, `NETS_RAVEN`, `TIMES`, `PACK`). Every board ID in scope, at 1440 desktop and 390 phone, attached to the PR next to the board PNG. Print at A4 for B04. | Tracking web pages touched, at 1440 and 390. iOS simulator (iPhone 17 Pro) and Android emulator shots of every touched screen, on both platforms. |
| Review | **An independent adversarial review before each release**, by a reviewer that did not build the milestone, against the boards and this plan. Blockers and majors are fixed before release, the same way ADVERSARIAL-REVIEW.md was handled. | The same review, plus a check that every change follows the seven compat rules. |
| Release | `deploy/publish.sh` with `pg_dump` first, health check, and a tested `--rollback`. Never on an event weekend. | `TRD/publish.sh`, migrations by the manual procedure, never within 48 hours of a scheduled game. Apps: TestFlight and Play internal first; Hex tests before submission. |

### 6.3 M0: repo hygiene and foundations

Scope:
- Merge #969 after approval. Close the 12 PRs and 42 issues per section 5 after approval. Disable `issue-handler.yml`.
- Register a self-hosted runner for `erichexter/milsim-planning` on wolf-prime. Replace `deploy.yml` with `ci.yml`.
- Remove Identity, JWT, magic link and global roles. Add the Tracking-session auth handler, the `Account` table, the
  `EventStaff` table and one per-event authorization policy. Fix the open hole in `RosterController` (no event check)
  and the duplicate-event lockout.
- Data model migration to `FactionPlan` as the root (event facts typed in by the leader), with `FactionStaff`;
  the path B `Field`/`FieldEvent` tables wait for M3.
- Web: base `/plan/`, DS1/DS2 tokens, dark theme, header with the product switcher, shared session module, sign-in
  (A01–A04), offline banner and unsaved-change guard (X01), load and error states (O04, O05).
- Hosting: `planning-pg`, `planning-api.service`, publish script, NAS backup, the `/plan` tunnel rule (section 2.1).
- Real email through Resend (replace the stub at `PL/Services/EmailService.cs:11`).
- Tracking: T0, plus Tracking web keeping the refresh token, plus Tracking web CI.

Acceptance tests:
- Sign in on `/airsoft`, open `/plan`: signed in, same user. Sign out on either: signed out on both.
- An expired access token refreshes without a sign-out; two tabs refreshing at once both stay signed in.
- A deleted Tracking account gets 401 in Planning within 60 seconds.
- After the tunnel change, `/airsoft`, `/airsoft-gw`, `/join`, `/meta` and the apps answer as before (curl checks and
  one 1.0.3 app session).
- CSP blocks an inline script injected into a briefing section.
- `publish.sh --rollback` restores the previous release.

### 6.4 M1: Plan my side, complete and shippable

One release at the end; three internal stages, each reviewed:

1. **Start and recruit** (about 3 weeks): landing (M01, M02), My plans and first run (O01–O03), the 3-step start with
   paste import (C01–C04, C05, C06), faction overview (E01, E02, E03), recruiting (E04), roster and import (R01–R04,
   R06), join pages (P01–P04, P02a, P03b), faction staff (A05, S03), "Free during beta" (S02), withdraw or delete
   before sending (S04), empty states (X02).
2. **Organize, brief, map** (about 4 weeks): units (H01–H03), briefing and print (B01–B04), map and the embedded
   editor (MP1–MP3, through T9), player pages (P05, P06). Start the Tracking track: T1 server deployed and the
   iOS/Android 1.0.4 builds submitted here.
3. **Send to Tracking for one side** (about 3–4 weeks): G01, G02, G02b, G03, G04 as a persisted job with the faction
   leader's API token, one row per step with the Tracking id it created, safe to retry, in the README section 2 order.
   Tracking: T1 live, T7, T3, T2, T8, T10, and G07, G08, G11.

Acceptance tests:
- With no other account on BLUFOR, a new user goes from O02 to a live Raven link in under 5 minutes (C01–C04).
- A pasted Google Form export of 176 rows reports "158 new, 18 updated, 2 to check" and keeps player-entered values;
  the same email from the link and the paste is one player.
- 200 joins through the link, including no-account-yet on a 390 phone (P02a); the 201st goes on Raven's waitlist.
- No path A screen mentions or requires a promoter or the other side, except C02's unticked invite.
- A duplicate callsign on Raven is refused. ATLAS (staff) can edit; a unit leader gets view only.
- Drag and keyboard assignment; leaders' annex only for unit leaders and up; B04 prints on one A4 page.
- The leader draws the AO; the tile test fails on a bad URL at zoom 13 and 18; pack size matches Tracking's formula.
- Every row of the G09 table is checked on the Tracking side with Tracking's own `GET` routes. Raven's game is owned by
  BARON; no other account is a member except Raven's staff and players.
- Stopping the send after the map step and retrying finishes without duplicates; players were not told until the end.
- A 1.0.2 and a 1.0.3 app join and play; a 1.0.4 app reads the Event briefing in airplane mode.
- Tracking web's editor works the same after the T9 move (its tests pass unchanged).

### 6.5 Beta with one real faction

One real faction leader, chosen by Hex, plans one side of a real event end to end. Entry: M0–M1 released and reviewed,
1.0.4 live in both stores, a written rollback (export the roster CSV and the print briefing). Exit: a dated issue log,
a go/no-go review, and the order of M2–M4.

### 6.6 M2: comms and after-send

Scope: radio nets (CM2), announcements (CM1), change requests (R05, P08), game-day view (G05), Send update (G06) with
conflicts, role changes as roster re-import, briefing versions, "download again" and unit rename (T5), withdraw after
sending (S04).

### 6.7 M3: path B, small-field annual event (after the beta)

Persona: a local field's owner or staffer running one multi-hour special event a year (one day, 40–150 players).
Scope: copy last year's event as the main start with the field's map and rules saved with the field (K01), one event
page with two sides auto-balanced and a single-level squad list, a one-page briefing, radio optional (K02), one sign-up
page where the field assigns sides (K03), gate check-in and walk-ups (K04), both games in Tracking (G10, T6; T4 if
wanted). It reuses the faction tools and changes no path A screen. Acceptance: year two takes minutes; walk-ups land
on the smaller side; friends stay together.

### 6.8 M4: promoter listing (optional, later)

PR1 only, if a promoter asks for it. A leader can start a plan from a listing; path A never requires one.

---

## 7. Risks

| # | Risk | Mitigation |
|---|---|---|
| 1 | **The tunnel change breaks live Tracking.** The ingress is replaced as a whole by one `PUT` (`TRD/cloudflare/setup-tunnel.sh:56-66`). | Read the live config first, add one rule, diff, curl every path right after, keep the old config for instant rollback, and do it on a weekday with no game. |
| 2 | **App review delays 1.0.4,** and players on 1.0.1–1.0.3 never see the Event briefing. | Start the Tracking track in the middle of M1 (stage 2). The first order says to update. The print briefing goes out by email. Nothing in the handoff needs 1.0.4 except reading the briefing in the app. |
| 3 | **One XSS exposes both products** (shared same-origin token). | Strict CSP on `/plan` and `/airsoft`, no raw HTML in Markdown, no third-party scripts, audit in CI (section 3.1). |
| 4 | **Tracking has no staging server.** Additions deploy straight to the live server. | Additive only, contract tests for each item, deploy outside event windows, `publish.sh --rollback`, migration backup procedure. |
| 5 | **The map editor package spans React 18 and 19** and two Vite versions. | Wide peer range or Tracking web to React 19 first; Tracking web tests must pass unchanged; pin exact versions. |
| 6 | **wolf-prime capacity.** 62 GB RAM with 53 GB in use on 2026-12-05, shared with CI runners and other services. | Planning adds about 0.5 GB; `MemoryMax` on the service; Planning is quiet on game day; watch memory in the heartbeat. |
| 7 | **The old code is less reusable than it looks.** It was generated by an agent pipeline: global roles, an email stub, invite links to missing routes, a roster route without an event check. | The table in 1.2 budgets a rewrite of the auth and role layer in M0; nothing ships without the adversarial review. |
| 8 | **Partial sends.** Tracking unit creation is not idempotent. | Persisted send job with the Tracking id per step; roster import is already idempotent on (event, email) (`TR/Program.cs:419-561`). |
| 9 | **Large sides.** Join codes cap at 300 uses (`TR/JoinCodes.cs:111-112`). | Per-platoon codes (README section 2); the cap raise stays optional. |
| 10 | **Planning depends on Tracking being up** for sign-in. | They run on the same box anyway; the 60-second cache rides out a Tracking restart. |

## 8. Questions only Hex can answer

Everything else above is defaulted.

1. **Approve architecture A and wolf-prime hosting?** This retires the Azure deploy workflow.
2. **Which faction at which real event is the beta?** One real faction leader (you, or one you know). That date sets
   the schedule.
3. **Approve the Tracking additions** in the order of section 4 (T1 is the only blocker), including an iOS and Android
   1.0.4 release for the Event briefing?
4. **Azure resources:** leave them idle (about $5–8 a month) or delete them after the Neon archive? Nothing is deleted
   without your call.
