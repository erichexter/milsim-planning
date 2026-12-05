// @page 07 · Go live (handoff to Tracking)
// G01 Go live, step 1: preflight + exactly what BLUFOR Tracking will get. Required items block; recommended items warn.
const b = board("G01 · Go live: check and preview — desktop 1440", 0, 0, 1440, 1060);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Go live in BLUFOR Tracking", null);
T(c, 40, 72, "Go live creates the games in BLUFOR Tracking (one per faction) from this plan. Players join with their BLUFOR account and play there, also without signal.", { size: 14.5, color: W.muted, w: 1080 });
const L = card(c, 40, 116, 520, 860, { name: "preflight" });
T(L, 24, 20, "Check", { size: 17, weight: 700, color: W.fg });
kicker(L, 24, 56, "Required");
const req = [["AO boundary drawn", "2.4 km² · Tracking needs it to start the game", "ok"], ["At least one faction with a leader", "Raven: BARON · Red Cell: GHOST", "ok"], ["Start and end time", "Sat Dec 12 07:00 – Sun Dec 13 13:00 (Central)", "ok"]];
req.forEach(([t, s, st], i) => { const ry = 80 + i * 58; IC(L, "check", 24, ry + 2, 18, W.ok, 2.4); T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg }); T(L, 54, ry + 22, s, { size: 13, color: W.muted, w: 440 }); });
kicker(L, 24, 262, "Recommended");
const rec = [["44 players not in a squad", "They go to Tracking as “Unassigned” in their faction. Leaders can place them in the field.", "warn", "Assign"], ["Radio conflict on 149.000", "Anvil and Red Cell HQ share a frequency.", "warn", "Fix"], ["14 players have no BLUFOR account", "They get the join link by email and make an account when they join.", "info", "See who"], ["Briefing: 3 sections marked “In Tracking”", "Mission, Schedule, Comms plan become pinned orders.", "ok", "Change"]];
rec.forEach(([t, s, st, a], i) => { const ry = 288 + i * 76; IC(L, st === "ok" ? "check" : st === "info" ? "info" : "warn", 24, ry + 2, 18, st === "ok" ? W.ok : st === "info" ? "#7FA6FF" : W.warn, 2.2);
  T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 360 }); T(L, 54, ry + 22, s, { size: 13, color: W.muted, w: 380, lh: 1.4 }); rlink(L, 496, ry, a, { size: 13.5 }); });
hr(L, 24, 600, 472);
T(L, 24, 618, "When", { size: 15, weight: 700, color: W.fg });
radio(L, 24, 650, false); T(L, 56, 650, "Now", { size: 14.5, color: W.fg });
radio(L, 24, 686, true); T(L, 56, 686, "Fri Dec 11, 18:00 (the evening before)", { size: 14.5, color: W.fg }); T(L, 56, 708, "Players get the join link then, with time to download the map at home.", { size: 13, color: W.muted, w: 420 });
wBtn(L, 24, 780, "Continue", { w: 472, h: 46 });
// preview of what Tracking gets
const P = card(c, 576, 116, 576, 860, { name: "what Tracking gets" });
T(P, 24, 20, "What BLUFOR Tracking gets", { size: 17, weight: 700, color: W.fg }); chip(P, 576 - 24 - 150, 22, "Planning → Tracking", "lime", { w: 150 });
const map = [["flag", "2 games, one per faction", "OP: KESTREL RIDGE · Raven and · Red Cell. Tracking has no faction level, and each side sees only its own players."], ["clock", "Time and place", "Dec 12 07:00 – Dec 13 13:00 · Kestrel Ranch"], ["layers", "Units", "Platoons and squads with leaders (5 + 18); command = faction leader role"],
  ["person", "Roster", "312 players with callsign, unit and role · 298 join with their account · 14 by email link"], ["map", "Event map", "AO boundary · MGRS grid · drone survey base layer, zoom 13–19 · 12 points"],
  ["book", "Orders", "3 briefing sections as pinned orders · radio plan as the Comms order"], ["qr", "Join", "Per faction: invite link (until the game ends) · gate QR (4 hours, renewable)"]];
map.forEach(([ic, t, s], i) => { const ry = 64 + i * 78; iconTile(P, 24, ry, ic, W.fg, W.ink, 40); T(P, 80, ry, t, { size: 14.5, weight: 700, color: W.fg }); T(P, 80, ry + 22, s, { size: 13.5, color: W.muted, w: 470, lh: 1.45 }); });
const nf = G(P, "not sent", 24, 64 + 7 * 78 + 6, 528, 132, W.ink, { r: 10 });
kicker(nf, 16, 14, "Stays in Planning");
T(nf, 16, 38, "Emails, emergency contacts, ticket numbers, waivers, loadouts, change requests, announcements history, sign-up answers.", { size: 13.5, color: W.muted, w: 496, lh: 1.5 });
return b.name;
