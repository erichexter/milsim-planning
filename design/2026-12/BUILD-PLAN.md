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
| Auth | **Tracking's bearer and refresh tokens, shared in same-origin `localStorage`. The Planning API checks each token against a new Tracking `GET /me` (cached 60 s).** | No second login, no cookie change in the live Tracking auth pipeline, and deleted accounts stop working in Planning too. |
| AI assistants | **An MCP server at `blufor.hexception.com/plan/mcp`, on the same BLUFOR account auth, through the same services and per-plan checks as the web UI** (section 3.3). | Hex, 2026-12-05: "there should be an mcp server so a leader could use an ai agent to do the setup." |

**Reworked 2026-12-05 for the faction leader** (README "Who plans"). Hex: "the plan my side is the primary use case.
it's easier for a faction leader to pick a system then convert a whole event." The root of Planning is a **faction
plan** (one side at one event), and one faction leader alone must get full value: no promoter, no OPFOR, no
event organizer on BLUFOR. Path B (a small field's once-a-year event) and a promoter listing come after the beta.

Milestones: M0 foundations, then **M1 Plan my side, complete and shippable** (faction workspace, recruiting and
import with email confirmation, units, briefing, side map, radio nets, change requests, announcements, Send to
Tracking for one side, updates after the send, withdraw, game day), then **a beta with one real faction**, then M2
hardening, then M3 path B (small-field annual event), then M4 an optional promoter listing. Rough total: **16 to 19
build weeks to the beta** (review 2 grew M1 by about 2 weeks). The Tracking track (T1 server and iOS/Android 1.0.4)
starts early in M1, because app review sets the critical path.

Decisions already made and not reopened here: Planning is online only; one BLUFOR account; Planning lives at
`blufor.hexception.com/plan` (same origin as Tracking); one Tracking game per side, created and owned by that side's
faction leader (path B: the organizer owns both side games); OPFOR is only a name in path A; legal
radio channels; "Free during beta"; loadout and chrono are deferred; offline briefing reaches players through a NEW Tracking "Event briefing".

---

## 1. Architecture

### 1.1 The two options

| | A. Own Planning API and database, Tracking is the identity provider (**recommended**) | B. Planning as a module inside FieldCoord.Api |
|---|---|---|
| One account, one session at the same origin | Yes. Planning reads the same `localStorage` token as Tracking web and validates it through Tracking (section 3). One small new Tracking route (`GET /me`). | Yes, with no extra work. This is B's main advantage. |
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
| EventPlayer (roster) | `PL/Data/Entities/EventPlayer.cs:3`; unique (event, email) at `AppDbContext.cs:76` | **Reuse and extend, keyed by faction plan:** email optional (a row with no email is a place to claim, with a claim token), unique (plan, email), team, Discord name, join status (on list, joined by link, waiting approval, waitlist, offered, gave up), bound `AccountId` once the email is confirmed, callsign with a "needs a new one" mark (one rule, review 2 M3), Tracking member wire id. |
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
   `GET /me` (new, T0; outside `/auth` because API tokens get 403 there, `TR/ApiTokens.cs:186`) with the same header,
   server to server on loopback, which T0 exempts from the per-IP limiter (login 30/min, `/auth/enter` 60/h would
   otherwise be one shared bucket for every Planning user). It caches the result for 60 seconds, keyed by a SHA-256 of
   the token. A 401 from Tracking is a 401 from Planning. The handler upserts a Planning `Account` row (Tracking user
   id, email, last seen). Planning keeps the display name itself (A02): Tracking never sets `AppUser.DisplayName`.
4b. **Email confirmation (review 2 B2, Q18).** Tracking's `REQUIRE_CONFIRMED_EMAIL` is off in prod
   (`TR/Program.cs:81-83`), and a rostered email row is claimed by whoever registers that address first
   (`TR/Program.cs:371-375`). So Planning sends a 6-digit code (Resend, 15 minutes) and stores `EmailConfirmedAt` on
   the `Account`. An account may claim a pasted row, a link join or a co-leader invite only after confirming. Send to
   Tracking gives a role above Soldier only to rows bound to a confirmed account; unconfirmed rows go with no role.
5. Refresh: a small shared session module (about 100 lines, the same file in both web apps) refreshes through
   `POST /airsoft-api/auth/refresh` at 80% of the token lifetime, or once after a 401. It uses `navigator.locks` so
   only one tab refreshes, and the `storage` event so other tabs and the other app pick up the new token. The 120 s
   reuse grace covers the rare race.
6. Sign out clears the three keys, which signs the user out of both products. That matches "one session". Tracking
   has no server sign-out (tokens are stateless). Account deletion already turns tokens into 401s.
7. **Send to Tracking** must run when nobody is signed in (scheduled send, G02b; retries, G04). When the faction
   leader **or a co-leader** schedules or makes the first send, Planning creates a Tracking personal API token for
   **that sender** with `POST /auth/tokens`, scope `write` (`TR/ApiTokens.cs:124-145`), named "BLUFOR Planning: <side>
   · <event>", stored encrypted with Data Protection. `POST /events` with it makes the sender the game's owner and
   FactionLeader (`TR/Program.cs:251-310`). Token limits (`TR/ApiTokens.cs:63,138-149,186`): no expiry, 50 per user,
   create and revoke need an interactive session, so Planning revokes the token at the owner's next sign-in after the
   game ends or after a takeover. **Takeover (Q21):** a co-leader asks; with no answer from the owner in 72 hours they
   become owner in Planning, and the scheduled send moves to a token of their own. Updates after the send use the
   sender's own session or token. Path B: the organizer's token, once per side. **Send into an existing game (Q23):**
   the sender picks a game from `/events/mine` where they are the owner; Planning merges by email and never re-imports
   the owner row with a lower role (that would demote it).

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
| Co-leader (`FactionStaff`) | Same as the leader, including the first and scheduled send (own account) and withdraw; not delete or transfer, except by the 72-hour takeover | FactionLeader, only once the email is confirmed |
| Platoon leader | View the side; own unit's emails | PlatoonLeader |
| Squad leader | View the side; own unit's emails | SquadLeader |
| Player | View the side; own nets; own assignment | Soldier |
| Field organizer (path B, after the beta) | Faction leader of both sides of the field's event, plus the event page and gate (K02, K04) | Owner and FactionLeader in both side games |

Tracking ranks above Soldier can invite (`TR/MemberCapabilities.cs:39`). `CanAdminEvent` is FactionLeader and above
(`TR/MemberCapabilities.cs:56`), which includes Marshal. That is why marshals and staff can move players on game day
(`PUT …/members/{w}/unit`, gated at `TR/EventAccess.cs:73-125`).

---

### 3.3 MCP server for AI assistants

Hex, 2026-12-05: "there should be an mcp server so a leader could use an ai agent to do the setup." A faction
leader connects Claude, ChatGPT or any MCP client and lets it do the setup of C01–C04, E04, H01, B01, MP2, CM2
and G01 for them. User guide: [docs/ai-assistant.md](../../docs/ai-assistant.md).

**Shape (follows Tracking's MCP server, `TR/McpTools.cs`, `TR/OAuthEndpoints.cs`, `TR/ApiTokens.cs`):**

| | |
|---|---|
| Endpoint | `POST /plan/mcp`, Streamable HTTP, stateless (each call is its own HTTP request with its own user and DbContext; a restart or the tunnel cannot strand a session). |
| Auth | The same BLUFOR account auth as the web API (section 3.1): the Planning API checks the bearer against Tracking `GET /me` (T0). An assistant uses a Tracking personal API token (`bft_…`, scope `read` or `write`) or Tracking's OAuth connector flow, which issues the same tokens. Planning publishes RFC 9728 metadata at `/plan/.well-known/oauth-protected-resource` naming Tracking (`/airsoft-api`) as the authorization server, and a 401 from `/plan/mcp` points there. T0's `/me` returns `via` and the token's id, name and scope, so Planning knows which token is acting. |
| Same rules as the UI | Every tool calls the same service the REST controller calls, and every service asks the one per-plan policy (`IPlanAccess`, section 3.2). A tool never reads or writes a table directly. Tests prove a token with no staff rights on a plan cannot see it. |
| Read vs write | A `read` token is refused on every write tool and on every non-GET REST call. |
| Interactive only | Confirming an email (Q18), granting or removing staff (S03, takeover) and creating or revoking API tokens are never tools, and the REST routes refuse API tokens (`403 interactiveOnly`). So an assistant cannot approve its own email confirmation or give itself staff rights. |
| Confirm step | Anything that emails players, sends to Tracking, withdraws, or changes who has access is two calls: the first returns a preview and a single-use **confirm token** (Data Protection–sealed: tool, plan, arguments hash, account, 10-minute expiry); the second call with that token does it. A changed argument, another account, or an expired or reused token is refused. |
| Rate limit | 60 MCP calls a minute per account (`RateLimit:McpPerMinute`), on top of the global per-account limit. |
| Audit | Every change lands in the plan's activity log (`PlanActivity.Via`) as "via AI assistant (token name)"; web changes say "web". |
| Revoke | The token or connected app is revoked in Settings; Planning stops accepting it within the 60 s `/me` cache. **Needs a Settings board** (S05 "AI assistants and API tokens": list with name, scope, last used, revoke; how to connect Claude/ChatGPT). Until it exists, the list lives in Tracking web's Settings › API tokens. |

**M0 (built):** the server, the auth, the rate limit, the activity-log channel, and two read-only tools:
`whoami` and `list_my_plans`.

**M1 tool set** (each a thin wrapper over the M1 service it names; † = confirm step):

| Tool | Does | Service / boards |
|---|---|---|
| `create_faction_plan` | Event name, start and end dates, time zone, field, side name, short name, color, cap, OPFOR name | FactionPlanService (C01, C02) |
| `import_roster` | Pasted text (tab-separated Sheets block, form export, Discord names-only list) or CSV, with C03's column matching and C03b's "names now, emails later" places to claim. **Dry run by default**: returns the R04-style preview (add N, update M, places to claim, callsigns marked). Applying needs `apply: true`; emailing the imported people is a separate †. | RosterService (C03, C03b, R03, R04) |
| `set_units` / `move_player` | Platoons and squads; move one player | HierarchyService (H01, H02) |
| `write_briefing_section` | Title, Markdown body, audience (side, leaders only), "In the Event briefing" toggle | ContentService (B01) |
| `set_map` / `validate_map` | AO polygon, points and zones with audience (everyone, platoon, squad; "leaders" stays in Planning); validate runs the tile test and the pack size (MP2, G01 limits) | Map service (MP2) |
| `set_radio_plan` | Nets from the legal channel lists only (US FRS/GMRS/MURS, EU PMR446, Q14), with the conflict check and the event's marshal net | Radio service (CM2) |
| `draft_announcement` | Writes a draft only; sending it is † | Announcements (CM1) |
| `get_send_readiness` | G01's checks: confirmed co-leader emails, callsign rule, Tracking limits, map tile test | Send service (G01) |
| `send_to_tracking` † | Send now, or schedule; first call returns G01/G02's preview | Send service (G01, G02, G02b) |
| `email_players` †, `withdraw` †, `add_co_leader` † (invite only; acceptance stays interactive) | | CM1, S04, S03/A05 |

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
| T0 | **Who am I** (review 2 M17) | `GET /me` → `{ userId, email, emailConfirmed, via, token }` (`token` = id, name, scope of a `bft_` token, for the MCP audit line), **outside `/auth`** (API tokens get 403 under `/auth`, `TR/ApiTokens.cs:186`). Bearer or API token. Loopback calls are exempt from the per-IP limiter; others get a per-user limit. No `displayName` (never set, `TR/Domain.cs:12`). | `me` | None | A test that an API token gets 200, a deleted account 401, and 100 loopback calls a minute are not limited. |
| T1 | **Event briefing** (blocks the handoff) | Tables `EventBriefingVersion` (Id, EventId, Version, PublishedAt, PublishedByUserId), `EventBriefingSection` (VersionId, Order, Title ≤ 200, BodyMarkdown ≤ 50,000, Audience `all\|leaders`), `EventBriefingFile` (Id, VersionId, Name, ContentType, SizeBytes, Sha256, StoragePath). `POST /events/{id}/briefing/files` (multipart, 25 MB per file, 150 MB per version); `PUT /events/{id}/briefing` (sections + file ids; always makes a new immutable version); `GET /events/{id}/briefing` (members; `leaders` sections only for SquadLeader and above, filtered on the server); `GET /events/{id}/briefing/files/{fileId}` (members; `ETag` = Sha256); `GET /events/{id}/briefing/version` (cheap check). Writes are added to the `NeedsAdmin` list (`TR/EventAccess.cs:73-125`). No acknowledgement and no link to orders. **No new gateway wire message in v1**: apps check the version when the game opens and when the map pack downloads. | `events.briefing` | 3 new tables | Old `GET /events/{id}`, `/events/mine` and orders requests against a game with a briefing: unchanged fields, and **no new order appears** (the briefing must never show up as an order in old apps). Publishing a briefing sends no gateway push. | **iOS and Android 1.0.4:** "Event briefing" row on the game screen (G08), a read-only reader with Markdown and files (G11), cached to disk with the map pack and readable offline. **Web:** read-only Briefing tab in `TRW/pages/EventLayout.tsx`. **Planning:** sends the version and shows its number. |
| T2 | **End time and time zone** (wanted; no longer blocking after the faction-led rework: without it the end time stays in Planning) | `Event.EndsAt` (DateTimeOffset?), `Event.TimeZone` (IANA id, ≤ 64, checked with `TimeZoneInfo.TryFindSystemTimeZoneById`). Optional on `POST /events` (record `CreateEvent`, `TR/Program.cs:997`) and on the edit (`EditEvent`, `TR/EventLifecycleEndpoints.cs:200`): **absent means unchanged** on edit. Returned by `Detail` (`TR/Program.cs:820`) and `/events/mine`. 400 + `reason` `endsBeforeStart` or `badTimeZone`. Invite-code expiry stays at start + 24 h (`TR/JoinCodes.cs:123-132`). | `events.endsAtTimeZone` | 2 nullable columns | Old iOS/Android `POST /events` and `PUT /events/{id}` without the fields: same status, and an existing `EndsAt` is not cleared. Old `Detail` decoding works when the fields are set. | iOS, Android, web: show start–end in the event's zone on the game card. Small. |
| T3 | **Planning link** (wanted; no longer blocking) | `Event.PlanningEventId` (Guid?, the faction plan), `Event.PlanningUrl` (accepted only if it starts with `https://blufor.hexception.com/plan/`, so it cannot become a phishing link), `Event.PlanningSide` (≤ 64), `Event.PlanningEventName` (≤ 200). Optional on create and edit; returned by `Detail` and `/events/mine`. | `events.planningLink` | 4 nullable columns | Same as T2, for create, edit and `/events/mine` with a linked game. | Web: "Planned in BLUFOR Planning" banner and ownership card (G07). iOS and Android 1.0.4: the same on the game screen (G08). |
| T4 | **Gate record** (path B only, after the beta and only if wanted: in path A the gate is the event's) | Table `GateScan` (Id, EventId, MemberId, ScannedAt, ScannedByUserId, Source `manual\|qr`). `POST /events/{id}/members/{wireId}/gate-scan`, `DELETE` the latest for an undo (NeedsAdmin, so marshals can do it). Roster read adds `gateScannedAt` beside `signedUp` and `checkedIn` (`TR/Program.cs:925-926`). Separate from joining and from `checkedIn`. | `members.gateScan` | 1 new table | Old roster requests: same fields; a scanned member still reads correctly. | v1: a marshal marks "At the gate" on Tracking web's roster and in the apps' roster. A QR scan flow can come later. Planning G05 reads `gateScannedAt`. |
| T5 | **Unit rename** (M1) | `PUT /events/{id}/units/{unitWireId}` `{ name }` (NeedsAdmin), next to create and list (`TR/CommandEndpoints.cs:21,54`). Same name rules as create. Pushes the changed unit like create does. | `units.rename` | None | Old `GET /events/{id}/units` after a rename: same shape, new name. | None needed in the apps (they reread units). Web editor gets a rename action. Planning G06 stops greying out renames when the feature is present. |
| T6 | **Event grouping in the game switcher** (path B, M3: in path A a leader has one game per event) | Server: nothing beyond T3 (`planningEventId`, `planningEventName`, `planningSide` in `/events/mine`). | uses `events.planningLink` | None | Covered by T3. | iOS 1.0.4 `GameSwitcherViews.swift:10` and Android 1.0.4: group the switcher by `planningEventId` under the event name, with the side as the row label (G10). |
| T7 | **Help page** "Download the map before you go" | Static page in Tracking web at `/airsoft/help/download-map`, linked from the first order (G02). | None | None | None | Web only. |
| T8 | **Family tokens in Tracking web** | Button fill #2F6BEB, link #6B9BFF, control border #636B7E, Inter (DS1, M16). | None | None | None | Web CSS; screenshots of every Tracking web page before and after. |
| T9 | **Shared map editor package** (M2) | Move `TRW/pages/Editor.tsx` (1,050 lines) and `TRW/pages/BaseLayerPanel.tsx` (313 lines) into `airsoft-app/packages/map-editor` with a storage adapter interface (load and save AO, grid, base layer, points, zones). Tracking web uses a Tracking adapter; Planning uses a Planning adapter. Published from airsoft-app CI as a private package; Planning pins an exact version. | None | None | Tracking web editor tests must pass unchanged after the move. | Peer dependencies must cover React 18 (Tracking web) and 19 (Planning web), or Tracking web moves to React 19 first. One MapLibre version for both. |
| T10 | **Product switcher in the Tracking web header** | Merge the two header copies (`TRW/pages/EventLayout.tsx:30-34` and `TRW/App.tsx:23-25`) into one component with "Planning · Tracking". | None | None | None | Web only. |
| T11 | **Role change** (optional, review 2 M8) | `PUT /events/{id}/members/{wireId}/role` `{ role }` (NeedsAdmin), changing only the role. Until it exists, Planning reads `GET …/roster` and re-imports the row with Tracking's current unit and callsign (re-import overwrites both, `TR/Program.cs:516-518`). | `members.role` | None | Old roster requests unchanged; a role change keeps a field move. | None in the apps. |

**Release order (review 2 §7):** T0, fixed per M17 (M0) → **T1 Event briefing server, and the iOS/Android 1.0.4
submission, early in M1** (app review is the critical path) → T9 map editor package (M1; until it lands MP2 embeds
Tracking's editor against a Planning adapter) → T5 unit rename (M1; one route, no migration) → T11 role route
(optional) → T7, T3, T2, T8, T10 (M1, wanted, not blocking) → path B after the beta: T4 (the home of the K04 gate:
offline check-in and walk-up add) and T6.

Not needed: binding `UserId` before check-in (G03 and G05 show only what Tracking reports) and a Tracking invite resend
(Planning sends its own email). Before the beta, check prod `APP_INVITE_URL` and `RESEND_API_KEY`. Turning on
`REQUIRE_CONFIRMED_EMAIL` is Hex's call after 1.0.4; Planning does not rely on it (Q18).

**Re-check after review 2:** path A still adds no required Tracking work beyond T0 and T1. A faction leader creating and
owning their own game is today's behavior (`TR/Program.cs:251-310`). T2, T3, T5, T7–T11 are wanted. T4 and T6 serve
path B. Rules the send job must respect: retry `POST /events` on 500 (`WireId` race); read back units, points and zones
before a retry (no idempotency key); validate the database caps that return 500 (unit label ≤ 32, unit name ≤ 64,
labels ≤ 120, location ≤ 200, order ≤ 1,000); remove with `revoke` (import is upsert only); never re-import the owner
with a lower role; mint walk-up codes as the owner (`kind:"invite"`; an issuer cannot mint above their own role).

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

Board IDs are the files in [boards/](boards/). All 80 boards are placed. CV, DS3 and G09 are references, not screens.
G07, G08, G10, G11 and K04 are built in airsoft-app. **Every M1 board links only to M1 screens** (review 2 B1).

| Milestone | Boards | Tracking work | Key acceptance tests | Effort |
|---|---|---|---|---|
| **M0** Foundations | DS1, DS2, A01, A02, A03, A04, X01, O04, O05, S01 (name and email); MCP skeleton (3.3) | T0 (fixed per review 2 M17); Tracking web keeps the refresh token; Tracking web CI | One session across `/airsoft` and `/plan`; refresh across tabs; 100 joins in 10 minutes cause no 429; `/plan` serves from wolf-prime with no change to any other path | **L**, 2–3 weeks |
| **M1** Plan my side, complete and shippable | MCP setup tools (3.3) and the new AI-assistant tokens board (S05); M01, M02, O01–O05, C01–C06, C03b, C03c, E01–E04, R01–R06, H01–H03, B01–B04, MP1–MP3, CM1, CM2, P01–P06, P02b, P08, A05, S01–S04, X01, X02, G01–G06, G09; Tracking boards G07, G08, G11 | T1 (server + 1.0.4 apps), T9, T5, T7, T3, T2, T8, T10; T11 optional | Section 6.4 | **XL**, 12–14 weeks (was 10–12; +2 for updates after the send, withdraw, radio nets, change requests, email confirmation) |
| **Beta** One real faction | M0–M1 in production | Watch `ClientTraffic` for old builds | One real faction leader plans and sends a side end to end; a dated issue log; go/no-go review | Calendar: the side's recruiting window (about 4–6 weeks) |
| **M2** Hardening after the beta | Review 2 deferrals: 360-px variants (P02a, P05), H01 platoon picker, R01 sort, MP2 offline state, 24-px targets and the X01 scrim, M01 screenshots | T11 if not done | Issues from the beta log fixed first | **M**, 2 weeks |
| **M3** Path B: small-field annual event | K00, K01, K02, K03, K04, G10 | T4 (gate and walk-up add, offline), T6 | Year two in minutes from K01; check-in and a walk-up add with the phone in airplane mode, synced later; a player with no app plays; no waiver acceptance is stored | **M**, 3 weeks, after the beta |
| **M4** Later: promoter listing (optional) | PR1 | None | A promoter lists a big event; a leader can start a plan from it; nothing in path A changes | **S**, 1 week, only if wanted |

Effort sizes are rough, for agent-driven work with Hex reviewing: S ≤ 1 week, M 1–3 weeks, L 2–4 weeks, XL 4+ weeks.
Rough total to the beta: **16 to 19 build weeks** (M0 + M1), plus the side's recruiting window. Path B reuses the
faction tools from M1 and must not change any path A screen.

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
- MCP server skeleton at `/plan/mcp` (section 3.3): auth, rate limit, activity-log channel, `whoami` and
  `list_my_plans`; a test that a token without staff rights on a plan cannot see it. User guide in `docs/`.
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

One release at the end; four internal stages, each reviewed:

1. **Start, confirm and recruit** (about 4 weeks): landing (M01, M02), My plans with "Sides I help plan" (O01–O03),
   the 3-step start with real paste import and places to claim (C01–C06, C03b), email confirmation (P02b, A05),
   overview (E01–E03), recruiting with approval of link joins (E04), roster and import (R01–R04, R06), join pages
   (P01–P04, P02a, P03b), co-leaders and takeover (A05, S03), S01, S02, X01, X02.
2. **Organize, brief, map, radio** (about 4 weeks): units (H01–H03), briefing and print (B01–B04), map with the
   Satellite default and the PDF trace layer (MP1–MP3; Planning converts the PDF to tiles; through T9), radio nets with
   CHIRP export (CM2), announcements (CM1), player pages and change requests (P05, P06, P08, R05). T1 server deployed
   and the iOS/Android 1.0.4 builds submitted at the start of this stage.
3. **Send to Tracking for one side** (about 3 weeks): G01, G02, G02b, G03, G04 as a persisted job with the sender's
   API token; send into a new game or one the sender owns; Planning's own player email with per-player resend.
Across all four stages: each stage adds its MCP tools from section 3.3 next to the service it wraps, with
the confirm step and a test that the tool and the screen give the same answer for the same account.

4. **After the send** (about 2 weeks): Send update (G06: moves, roles with the current unit kept, removals by revoke,
   start moved, briefing versions, AO and points, unit rename via T5), withdraw (S04), game day (G05).

Acceptance tests:
- With no other account on BLUFOR, a new user goes from O02 to a live Raven link in under 5 minutes (C01–C04).
- A ticket export (.xlsx, .xls and .csv) of 300 rows with a Team column filters to 164 BLUFOR rows; a buyer with 3
  attendee tickets becomes 3 players; payment columns (amount, card) are dropped before storage and never written.
- A paste from a Facebook event's Going list (222 lines with "Going · 2 mutual friends", "Message", "Add friend")
  gives 64 clean names as places to claim; nobody is emailed unless ticked.
- The join pages (P01, P02, P02a, P02b) work in Facebook's and Messenger's in-app browsers (iOS and Android): sign-in,
  code confirmation and the store links; the link preview (og:image, og:title, og:description) renders in Facebook,
  Messenger and iMessage.
- A rostered co-leader email that nobody confirmed cannot gain FactionLeader in Tracking (B2). An account that
  registers someone else's pasted email cannot claim that row without the code sent to that address.
- A link join not on the imported list sees nothing of the plan until approved.
- One duplicate-callsign rule on paste, CSV and link join; the send is blocked until callsigns are unique and storable.
- A co-leader can make the first send; a 72-hour takeover moves the scheduled send to the new owner.
- A role change after a field move keeps the move (M8). A moved start reschedules the game and its codes.
- Every row of the G09 table is checked on the Tracking side with Tracking's own `GET` routes. Stopping the send after
  the map step and retrying adds nothing twice.
- G03 shows no sign-in count before game day; G05 counts match Tracking's check-in.
- P02a works at 320 px wide.
- A 1.0.2 and a 1.0.3 app join and play; a 1.0.4 app reads the Event briefing in airplane mode.
- No path A screen mentions or requires a promoter or OPFOR, except C02's unticked "Invite the OPFOR leader".
- An AI assistant with a `write` token sets up Raven from the example prompt in docs/ai-assistant.md; nothing is
  emailed or sent until the confirm token is used; a `read` token and a stranger's token are refused.

### 6.5 Beta with one real faction

One real faction leader, chosen by Hex, plans one side of a real event end to end. Entry: M0–M1 released and reviewed,
1.0.4 live in both stores, a written rollback (export the roster CSV and the print briefing). Exit: a dated issue log,
a go/no-go review, and the order of M2–M4.

### 6.6 M2: hardening after the beta

The beta's issue log first, then review 2's deferred items: 360-px variants of P02a, P05 and K04-style stat rows, the
H01 platoon picker for 10+ platoons, R01 column sort, the MP2 offline state, 24 × 24 px targets (44 px on phones) for
the copy icon and "⋯" menus, the offline banner above the X01 scrim, and product screenshots on M01.

### 6.7 M3: path B, small-field annual event (after the beta)

Persona: a local field's owner or staffer running one multi-hour special event a year (one day, 40–150 players).
Scope: the field page with map, rules, waiver link, staff and a transferable owner (K00); copy last year's event as the
main start (K01, email sent on publish); one event page with two sides auto-balanced and a single-level squad list, a
one-page briefing, radio optional (K02); one sign-up page where the field assigns sides and the waiver is a link only
(K03); the gate in Tracking on the staffer's phone, offline, with walk-ups added to the roster (K04, T4); both games in
Tracking (G10, T6). Tracking is optional for players. It reuses the faction tools and changes no path A screen. Acceptance: year two takes minutes; walk-ups land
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
| 11 | **An AI assistant acts for a leader and gets it wrong**: emails 200 players, sends a half-built side, or is talked into it by text it read (prompt injection from a pasted sheet or a briefing). | The confirm step (3.3): every tool that emails players, sends to Tracking, withdraws or changes access returns a preview and a single-use confirm token bound to the tool, plan, arguments and account; import is a dry run by default; interactive-only actions are never tools; `read` tokens cannot write; per-account rate limit; every action in the activity log as "via AI assistant (token name)"; revoke in Settings. |

## 8. Questions only Hex can answer

Everything else above is defaulted, including review 2's six decisions (README Q18–Q23).

1. **Approve architecture A and wolf-prime hosting?** This retires the Azure deploy workflow.
2. **Which faction at which real event is the beta?** One real faction leader (you, or one you know). That date sets
   the schedule.
3. **Approve the Tracking additions** in the order of section 4 (T0 as fixed, T1 the only blocker), including an iOS
   and Android 1.0.4 release for the Event briefing?
4. **Azure resources:** leave them idle (about $5–8 a month) or delete them after the Neon archive? Nothing is deleted
   without your call.
5. **`REQUIRE_CONFIRMED_EMAIL` in Tracking:** turn it on after 1.0.4? Planning confirms emails either way.
