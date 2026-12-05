// @page 07 · Send to Tracking (handoff)
// G09 Handoff map: each Planning object → what it becomes in each Tracking game → the Tracking call, VERIFIED against
// erichexter/airsoft-app services/FieldCoord.Api (file:line) or labelled NEW TRACKING WORK. Order = sending order (B3).
const b = board("G09 · Handoff map: Planning to Tracking API — 1440", 0, 2550, 1440, 1420);
const c = G(b, "content", 0, 0, 1440, 1420, W.bg);
wedge(c, 60, 48, 36); T(c, 108, 48, "Planning → Tracking handoff", { size: 28, weight: 800, color: W.fg });
T(c, 108, 88, "One side's game, sent in this order by the faction leader or a co-leader (the sender becomes owner). Our email and the first order go last. Same table as README §3.", { size: 15, color: W.muted, w: 1240 });
const cols = [["#", 44], ["In BLUFOR Planning", 250], ["In the side's Tracking game", 330], ["Tracking call · evidence · caveat", 560], ["Status", 136]];
const V = { chip: ["Verified", "ok"] }, NW = { chip: ["New work", "lime"] }, P = { chip: ["Partly", "warn"] };
const ev = (t) => ({ t, mono: true, size: 12 });
const rows = [
  ["1", "Faction plan (one side)", "One game; sender = owner + FactionLeader", ev("POST /events · Program.cs:251-310 · retry on 500 (WireId race)"), V],
  ["2", "End time, time zone", "—", ev("none: StartsAt only · Domain.cs:35"), NW],
  ["3", "Co-leaders", "FactionLeader rows, confirmed emails only", ev("roster role column · Program.cs:491 · email claim :371-375"), P],
  ["4", "Platoons, squads", "Units (Platoon | Squad)", ev("POST …/units · CommandEndpoints.cs:21 · no idempotency key"), P],
  ["5", "Roster: callsign, unit, role", "Members", ev("POST …/roster · Program.cs:419 · unit label ≤ 32 (FieldCoordDb.cs:100)"), P],
  ["6", "AO, grid, base layer", "Boundary, grid, https XYZ basemap", ev("AoConfigEndpoints.cs:29,31,38 · attestation :157-173"), V],
  ["7", "Points, zones", "Faction, platoon or squad audience", ev("GameplanEndpoints.cs:24,357-395 · ZoneEndpoints.cs:38 · no \"leaders\""), P],
  ["8", "Briefing sections, nets, files", "Event briefing (read-only, offline)", ev("none: orders are plain text ≤ 1000"), NW],
  ["9", "Download reminder", "First order (apps poll; no push)", ev("POST …/orders · GameplanEndpoints.cs:63"), V],
  ["10", "Player email", "Planning's own email; invite only marks rows", ev("POST …/invites · Program.cs:576-613 · once per member"), P],
  ["11", "Walk-ups", "Invite-kind code: roster + 10%, ≤ 300", ev("JoinCodes.cs:103-132,328 · no unit, blank callsign"), P],
  ["12", "Move a player after sending", "Member unit", ev("PUT …/members/{w}/unit · CommandEndpoints.cs:85 · EventAccess.cs:73-125"), V],
  ["13", "Role change after sending", "Member role, current unit kept", ev("re-import overwrites unit + callsign · Program.cs:516-518"), P],
  ["14", "Remove a player after sending", "Member revoked", ev("POST …/members/{w}/revoke · Program.cs:749"), V],
  ["15", "Start moved", "Game rescheduled; codes move", ev("PUT /events/{id} · EventLifecycleEndpoints.cs:61-72"), V],
  ["16", "Unit rename", "—", ev("none: no unit update route · CommandEndpoints.cs:21,54"), NW],
  ["17", "Game-day view (G05)", "Checked in, from game day only", ev("GET …/roster · Program.cs:563,925 · UserId at check-in :665-672"), P],
  ["18", "Link back to the plan", "—", ev("none (T3)"), NW],
  ["19", "Withdraw", "Game ended (cannot be undone)", ev("POST /events/{id}/end · EventLifecycleEndpoints.cs:96,121"), V],
  ["20", "Scheduled sends", "Sender's API token (write)", ev("ApiTokens.cs:124-149,186 · no expiry, 50 per user"), P],
  ["21", "Send into a game you own", "That game, owner only", ev("GET /events/mine · owner check"), V],
];
table(c, 60, 140, 1320, cols, rows.map(r => r.map((x, i) => i === 0 ? { t: x, color: W.muted, mono: true } : x)), { rh: 50 });
note(c, 60, 140 + 42 + 21 * 50 + 20, 1320, "Tracking gets each player's email to match their account. Never sent: emergency contacts, ticket numbers, join answers, change requests, announcements, the trace layer, leaders-only points, co-leaders-only sections, unclaimed places. One BLUFOR account (POST /auth/enter, AuthEnter.cs): a Planning sign-up is the same person in Tracking.", "info");
return b.name;
