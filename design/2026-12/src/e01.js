// @page 04 · Faction workspace
// E01 Faction overview (path A, the main case): BARON plans Task Force Raven alone for an outside event he typed in.
// Everything is scoped to Raven. Nobody else (promoter, other side) has to use BLUFOR.
const b = board("E01 · Faction overview (Raven) — desktop 1440", 0, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Overview");
pTitle(c, SIDE.name, null);
T(c, 40, 72, EV.name + " · " + EV.date + " · " + EV.where, { size: 14.5, color: W.muted });
wBtn(c, 1152 - 150, 30, "Player view", { kind: "ghost", w: 150, icon: "eye" });
wBtn(c, 1152 - 150 - 12 - 220, 30, "Copy Raven link", { kind: "ghost", w: 220, icon: "link" });
const ev = G(c, "event source", 40, 112, 1112, 44, W.ink, { r: 10, stroke: W.line });
IC(ev, "flag", 14, 12, 20, W.muted);
TC(ev, 44, 0, 44, "Event facts you typed in: OP: KESTREL RIDGE · Kestrel Ranch · Dec 12–13. Opponent: Red Cell (about 200). Tickets are the event's.", { size: 13.5, color: W.fg, w: 900 });
rlink(ev, 1096, 13, "Edit");
const y = 172;
const stats = [["Signed up for Raven", "164", "of 200 Raven places (your cap)", 164 / 200, FX.blu], ["In a squad", "138", "26 not assigned yet", 138 / 164, W.ok],
  ["Change requests", "3", "waiting for you", 0, W.warn], ["Days to the event", "7", "Sat Dec 12, gate 06:30", 0, W.accent]];
const sw = (1112 - 3 * 16) / 4;
stats.forEach(([l, v, s, f, col], i) => { const k = card(c, 40 + i * (sw + 16), y, sw, 128, { name: "stat: " + l });
  kicker(k, 20, 18, l); T(k, 20, 40, v, { size: 32, weight: 800, color: W.fg }); T(k, 20, 84, s, { size: 13, color: i === 2 ? W.warn : W.muted });
  if (f) bar(k, 20, 108, sw - 40, f, { color: col }); });
const rc = card(c, 40, y + 152, 680, 600, { name: "readiness checklist" });
cardHead(rc, "Ready to send Raven to Tracking?", { sub: "Sending creates Raven's game in BLUFOR Tracking. Only Raven is sent; nobody else needs BLUFOR." });
const steps0 = [
  ["Event facts", "Gate 06:30 · game Sat 09:00 – Sun 13:00 · Central time", "done", "View"],
  ["Recruiting", "Raven link open until Dec 10 · CSV from your Discord form imported", "done", "Open"],
  ["Roster", "164 signed up · 138 in a squad · 26 not assigned", "warn", "Assign 26"],
  ["Units", "5 platoons · 14 squads · 2nd Plt “Anvil” and 2-2 have no leader", "warn", "Fix"],
  ["Briefing", "OPORD, comms and SOP: 6 sections published", "done", "Open"],
  ["Map", "AO drawn from the field map · 9 points · tile test passed", "done", "Open"],
  ["Radio", "8 nets on US channels · avoids the event's marshal net (MURS 1)", "done", "Open"],
];
steps0.forEach(([t, s, st, a], i) => { const ry = 92 + i * 58;
  const col = st === "done" ? W.ok : W.warn;
  const dot = G(rc, "status: " + t, 20, ry + 8, 26, 26, st === "done" ? "#142A20" : "#2B2414", { r: 13 });
  IC(dot, st === "done" ? "check" : "warn", 5, 5, 16, col, 2.4);
  T(rc, 60, ry + 2, t, { size: 14.5, weight: 600, color: W.fg }); T(rc, 60, ry + 23, s, { size: 13, color: st === "done" ? W.muted : col, w: 470 });
  rlink(rc, 660, ry + 12, a);
  if (i < steps0.length - 1) hr(rc, 60, ry + 52, 600); });
const gl = G(rc, "send row", 20, 92 + 7 * 58 + 16, 640, 52, "#142A20", { r: 10, stroke: "#24563D" });
IC(gl, "play", 16, 16, 20, W.ok); TC(gl, 46, 0, 52, "Required items done · 2 recommendations", { size: 14.5, weight: 700, color: W.ok });
wBtn(gl, 640 - 12 - 200, 8, "Review and send", { w: 200, h: 36 });
const rx = 40 + 680 + 16, rw = 1112 - 680 - 16;
const st = card(c, rx, y + 152, rw, 236, { name: "faction staff" });
cardHead(st, "Raven staff", { action: "Manage" });
[["BA", "BARON (you)", "Faction leader"], ["AT", "ATLAS · Jo Park", "Co-leader"], ["KN", "KNOX · Marcus Lee", "1st Platoon leader"]].forEach(([a, n, r], i) => { const ry = 58 + i * 52;
  ini(st, 20, ry, a, 32, { fill: FX.bluBg, color: FX.bluFg }); T(st, 64, ry, n, { size: 14, weight: 600, color: W.fg }); T(st, 64, ry + 19, r, { size: 12.5, color: W.muted }); });
const ac = card(c, rx, y + 152 + 252, rw, 348, { name: "recent activity" });
cardHead(ac, "Recent activity", { action: "All" });
const acts = [["WREN asked to move to squad 1-2", "12 min ago", "inbox"], ["9 players joined Raven", "today", "userPlus"], ["ATLAS published Briefing › Comms", "2 days ago", "book"],
  ["LYNX was made Squad leader, 2-1", "3 days ago", "shield"], ["You redrew the AO from the new field map", "Dec 2", "map"]];
acts.forEach(([t, w2, ic], i) => { const ay = 58 + i * 52; IC(ac, ic, 20, ay + 2, 18, W.muted); T(ac, 50, ay, t, { size: 13.5, color: W.fg, w: rw - 160 }); T(ac, rw - 20 - 90, ay, w2, { size: 12.5, color: W.muted, w: 90, align: "right" }); });
return b.name;
