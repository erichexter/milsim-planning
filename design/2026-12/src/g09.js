// @page 07 · Go live (handoff to Tracking)
// G09 Handoff map: every Planning object, what it becomes in BLUFOR Tracking and the Tracking API call (FieldCoord.Api).
const b = board("G09 · Handoff map: Planning to Tracking API — 1440", 0, 2300, 1440, 1000);
const c = G(b, "content", 0, 0, 1440, 1000, W.bg);
wedge(c, 60, 48, 36); T(c, 108, 48, "Planning → Tracking handoff", { size: 28, weight: 800, color: W.fg });
T(c, 108, 88, "What Go live sends. Everything in the Tracking column works offline. Tracking units are Platoon | Squad only, so each faction becomes its own game.", { size: 15, color: W.muted, w: 1200 });
const cols = [["In BLUFOR Planning", 290], ["Becomes in Tracking", 320], ["Tracking API call", 470], ["When", 240]];
const rows = [
  ["Event × each faction", "One game per faction (scheduled)", { t: "POST /events  (×2)", mono: true }, "Go live"],
  ["Faction leader", "FactionLeader role in that game", { t: "PUT …/members/{w}/unit + role", mono: true }, "Go live · update"],
  ["Platoons, squads, leaders", "Units + leader roles", { t: "POST /events/{id}/units", mono: true }, "Go live · update"],
  ["Roster (callsign, unit, role)", "Members", { t: "POST /events/{id}/roster · PUT …/members/{w}/unit", mono: true, size: 12.5 }, "Go live · update"],
  ["AO boundary + grid", "Boundary + grid", { t: "PUT /events/{id}/boundary · /grid", mono: true }, "Go live · update"],
  ["Base layer + zoom range", "Basemap; offline pack bounds", { t: "PUT /events/{id}/basemap", mono: true }, "Go live · update"],
  ["Points of interest", "POIs / zones", { t: "POST /events/{id}/pois · /zones", mono: true }, "Go live · update"],
  ["Briefing sections “In Tracking”", "Pinned orders", { t: "POST /events/{id}/orders", mono: true }, "Go live · update"],
  ["Radio plan", "Comms order", { t: "POST /events/{id}/orders", mono: true }, "Go live · update"],
  ["Sign-up list (accounts)", "Invite link + gate QR", { t: "POST /events/{id}/invites · /join-codes", mono: true }, "Go live"],
  [{ t: "Check-in view (G05)", color: W.muted }, { t: "← joined members + gate scans", color: W.muted }, { t: "GET /events/{id}/roster  (+ gate scans: new)", mono: true, color: W.muted }, { t: "Every minute while open", color: W.muted }],
];
table(c, 60, 140, 1320, cols, rows, { rh: 52 });
note(c, 60, 140 + 42 + 11 * 52 + 24, 1320, "Not sent: emails, emergency contacts, ticket numbers, waivers, loadouts, sign-up answers, change requests, announcement history. One BLUFOR account (POST /auth/enter) is used by both products, so a player who signs up in Planning is the same member in Tracking.", "info");
T(c, 60, 140 + 42 + 11 * 52 + 110, "Endpoints are from services/FieldCoord.Api in erichexter/airsoft-app (Dec 2026). A planning link on the Tracking game (planningEventId + URL) is a new field: see README open questions.", { size: 13, color: W.muted, w: 1320 });
return b.name;
