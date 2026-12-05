// @page 07 · Send to Tracking (handoff)
// G01 Go live, step 1: check + exactly what each Tracking game gets. Required items block (incl. the map pack check, B3/M6,
// unique callsigns per side, M13, and join-code sizes, B2). Recommended items warn (incl. items both sides can see, B4).
const b = board("G01 · Send to Tracking: check and preview — desktop 1440", 0, 0, 1440, 1200);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Send to BLUFOR Tracking", null);
T(c, 40, 72, "Creates one game per side in BLUFOR Tracking from this plan. Players play there, also without signal. Planning stays open for changes.", { size: 14.5, color: W.muted, w: 1080 });
const L = card(c, 40, 116, 520, 1004, { name: "check" });
T(L, 24, 20, "Check", { size: 17, weight: 700, color: W.fg });
kicker(L, 24, 56, "Required");
const req = [["AO boundary drawn", "2.4 km² · 6 points"], ["A faction leader on each side", "Raven: BARON · Red Cell: GHOST"], ["Game start and end", "Sat Dec 12 09:00 – Sun Dec 13 13:00, Central time"],
  ["Base layer tile test", "Loaded at zoom 13 and 18 today, 17:58"], ["Map pack within Tracking limits", PACK.tiles + " (warn 12,000 · refuse 40,000) · zoom 13–18"],
  ["Callsigns unique on each side", "312 checked · 0 duplicates"], ["Join codes fit Tracking's limit", "Raven 181 uses, Red Cell 163 (roster + 10%, max 300)"]];
req.forEach(([t, s], i) => { const ry = 80 + i * 50; IC(L, "check", 24, ry + 2, 18, W.ok, 2.4); T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 440 }); });
kicker(L, 24, 440, "Recommended");
const rec = [["44 players not in a squad", "They join Tracking without a unit. Faction leaders can place them there.", "warn", "Assign"],
  ["2 units have no leader", "2nd Platoon “Anvil” and squad 2-2 Arrow.", "warn", "Fix"],
  ["FRS 3 is used by both sides", "Anvil (Raven) and Red HQ (Red Cell).", "warn", "Fix"],
  ["3 items both sides can see", "Point CP1 Relay, zone Out of play: barn, section Situation. Check they hide nothing.", "warn", "Review"],
  ["14 players have no BLUFOR account", "Tracking emails them; they make an account with that email.", "info", "See who"]];
rec.forEach(([t, s, st, a], i) => { const ry = 466 + i * 70; IC(L, st === "info" ? "info" : "warn", 24, ry + 2, 18, st === "info" ? "#7FA6FF" : W.warn, 2.2);
  T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 360 }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 380, lh: 1.4 }); rlink(L, 496, ry, a); });
hr(L, 24, 822, 472);
T(L, 24, 838, "When", { size: 15, weight: 700, color: W.fg });
radio(L, 24, 868, false); T(L, 56, 868, "Now", { size: 14.5, color: W.fg });
radio(L, 24, 900, true); T(L, 56, 900, "Fri Dec 11, 18:00 (the evening before)", { size: 14.5, color: W.fg });
wBtn(L, 24, 936, "Continue", { w: 472, h: 46 });
const P = card(c, 576, 116, 576, 1004, { name: "what Tracking gets" });
T(P, 24, 20, "What each game in BLUFOR Tracking gets", { size: 17, weight: 700, color: W.fg });
const map = [["flag", "2 games, one per side", "OP: KESTREL RIDGE · Raven and · Red Cell. Tracking has no faction level; each side sees only its own players.", false],
  ["clock", "Start time", "Sat Dec 12, 09:00. Tracking stores only a start; end time and time zone stay in Planning.", "END TIME + TIME ZONE: NEW TRACKING WORK"],
  ["shield", "Event staff in both games", "You and Sam Ortiz as Faction leader; marshal Dee Marsh as Marshal.", false],
  ["layers", "Units and roster", "That side's platoons and squads; players with callsign, unit and role. Leaders = member roles.", false],
  ["map", "Event map", "AO, grid, base layer, and only the points and zones for that side or all sides.", false],
  ["book", "Event briefing", "That side's sections marked “In Tracking”, the radio plan and files; read-only and offline.", "NEW TRACKING WORK"],
  ["list", "First order", "“Download the event map before you drive out.” A plain order, sent after everything else arrived.", false],
  ["qr", "Invites and join link", "Tracking emails each rostered player (no code needed). One join link per side for walk-ups: works until Sun Dec 13, 09:00.", false]];
map.forEach(([ic, t, s, nw], i) => { const ry = 62 + i * 92; iconTile(P, 24, ry, ic, W.fg, W.ink, 40); T(P, 80, ry, t, { size: 14.5, weight: 700, color: W.fg }); T(P, 80, ry + 21, s, { size: 13.5, color: W.muted, w: 470, lh: 1.45 }); if (nw) newWork(P, 80, ry + 64, nw); });
const nf = G(P, "stays in Planning", 24, 62 + 8 * 92 + 4, 528, 112, W.ink, { r: 10 });
kicker(nf, 16, 14, "Stays in Planning");
T(nf, 16, 38, "Emails, emergency contacts, ticket numbers, waivers, sign-up answers, change requests, announcements, files not marked for Tracking.", { size: 13.5, color: W.muted, w: 496, lh: 1.5 });
return b.name;
