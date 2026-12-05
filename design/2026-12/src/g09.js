// @page 07 · Send to Tracking (handoff)
// G09 Handoff map: each Planning object → what it becomes in each Tracking game → the Tracking call, VERIFIED against
// erichexter/airsoft-app services/FieldCoord.Api (file:line) or labelled NEW TRACKING WORK. Order = sending order (B3).
const b = board("G09 · Handoff map: Planning to Tracking API — 1440", 0, 2500, 1440, 1180);
const c = G(b, "content", 0, 0, 1440, 1180, W.bg);
wedge(c, 60, 48, 36); T(c, 108, 48, "Planning → Tracking handoff", { size: 28, weight: 800, color: W.fg });
T(c, 108, 88, "In sending order. Every call runs once per side's game, as an event-staff member of that game. Invites and the first order go last.", { size: 15, color: W.muted, w: 1240 });
const cols = [["#", 44], ["In BLUFOR Planning", 280], ["In each Tracking game", 300], ["Tracking call · evidence", 500], ["Status", 196]];
const V = { chip: ["Verified", "ok"] }, NW = { chip: ["New work", "lime"] }, P = { chip: ["Partly", "warn"] };
const ev = (t) => ({ t, mono: true, size: 12 });
const rows = [
  ["1", "Event × each side", "Game (Scheduled), start time", ev("POST /events · Program.cs:251"), V],
  ["2", "End time, time zone", "—", ev("none: Event has StartsAt only · Domain.cs:35"), NW],
  ["3", "Organizer, co-organizers, marshals", "FactionLeader / Marshal members", ev("POST /events/{id}/roster, role column · Program.cs:419"), V],
  ["4", "Platoons, squads", "Units (Platoon | Squad)", ev("POST /events/{id}/units · CommandEndpoints.cs:21"), V],
  ["5", "Roster: callsign, unit, role", "Members (leaders = roles)", ev("POST /events/{id}/roster · Program.cs:419"), V],
  ["6", "AO boundary, grid, base layer", "Boundary, grid, basemap", ev("PUT boundary / grid / basemap · AoConfigEndpoints.cs:29,31,38"), V],
  ["7", "Points, zones (that side + all sides)", "POIs, zones", ev("POST pois · GameplanEndpoints.cs:24 · zones · ZoneEndpoints.cs:38"), V],
  ["8", "Briefing sections, radio plan, files", "Event briefing (read-only, offline)", ev("none: orders are plain text ≤ 1000, no pin or edit"), NW],
  ["9", "Download reminder", "First order (plain text)", ev("POST /events/{id}/orders · GameplanEndpoints.cs:63"), V],
  ["10", "Rostered players", "Invite email (sign in by email)", ev("POST /events/{id}/invites · Program.cs:576"), V],
  ["11", "Walk-ups", "Join code: roster + 10%, ≤ 300 uses", ev("POST /events/{id}/join-codes · JoinCodes.cs:328, cap :112"), V],
  ["12", "Move a player after sending", "Member unit", ev("PUT …/members/{w}/unit · CommandEndpoints.cs:85 (admin, EventAccess.cs:44)"), V],
  ["13", "Unit rename", "—", ev("none: no unit update route · CommandEndpoints.cs:21,54"), NW],
  ["14", "Game-day view (G05)", "← signed in, phone ready", ev("GET /events/{id}/roster · Program.cs:563, fields :925"), P],
  ["15", "Gate scan, map downloaded, Planning link", "—", ev("none"), NW],
];
table(c, 60, 140, 1320, cols, rows.map(r => r.map((x, i) => i === 0 ? { t: x, color: W.muted, mono: true } : x)), { rh: 50 });
note(c, 60, 140 + 42 + 15 * 50 + 20, 1320, "Not sent: emails, emergency contacts, ticket numbers, waivers, sign-up answers, change requests, announcements, files not marked for Tracking. Players sign in with one BLUFOR account (POST /auth/enter, AuthEnter.cs), so a Planning sign-up is the same person in Tracking.", "info");
return b.name;
