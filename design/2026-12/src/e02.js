// @page 04 · Faction workspace
// E02 Faction overview on a phone (BARON, Raven). Same content as E01, one column; tabs scroll sideways.
const b = board("E02 · Faction overview (Raven) — mobile 390", 1540, 0, 390, 1160);
let y = mHeader(b);
const hd = G(b, "event title", 0, y, 390, 92, W.bg);
R(hd, 16, 14, 4, 26, FX.blu, { r: 2 }); T(hd, 28, 14, SIDE.name, { size: 20, weight: 800, color: W.fg }); T(hd, 16, 42, EV.name + " · Dec 12–13", { size: 13, color: W.muted });
chip(hd, 16, 64, "Recruiting", "open", { dot: true });
y = mTabs(b, y + 92, ["Overview", "Recruiting", "Roster", "Units", "Briefing", "Map"], "Overview");
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const st = [["Raven", "164", "of 200"], ["In a squad", "138", "26 to go"], ["Requests", "3", "waiting"], ["Event in", "7 d", "Dec 12, gate 06:30"]];
st.forEach(([l, v, s], i) => { const k = card(c, 16 + (i % 2) * 183, 16 + Math.floor(i / 2) * 100, 175, 88, { name: "stat: " + l });
  kicker(k, 14, 12, l, { size: 10.5 }); T(k, 14, 30, v, { size: 24, weight: 800, color: W.fg }); T(k, 14, 62, s, { size: 12, color: i === 2 ? W.warn : W.muted }); });
const rc = card(c, 16, 224, 358, 470, { name: "readiness" });
T(rc, 16, 16, "Ready to send to Tracking?", { size: 16, weight: 700, color: W.fg }); T(rc, 16, 40, "Required items done · 2 to look at", { size: 13, color: W.muted });
const it = [["Event facts", "done"], ["Recruiting", "done"], ["Roster: 26 not assigned", "warn"], ["Units: 2 leaders missing", "warn"], ["Briefing", "done"], ["Map: Raven points", "done"], ["Map: tile test + pack", "done"], ["Radio", "done"]];
it.forEach(([t, s], i) => { const ry = 72 + i * 46; const col = s === "done" ? W.ok : s === "warn" ? W.warn : W.err;
  IC(rc, s === "done" ? "check" : "warn", 16, ry + 12, 18, col, 2.4); TC(rc, 46, ry, 46, t, { size: 14.5, color: s === "done" ? W.fg : col, weight: s === "done" ? 400 : 600 });
  IC(rc, "chevRight", 358 - 34, ry + 14, 16, W.muted); if (i < it.length - 1) hr(rc, 46, ry + 45, 296); });
const gl = G(c, "send note", 16, 710, 358, 64, W.ink, { r: 10, stroke: W.line }); IC(gl, "info", 14, 22, 20, "#7FA6FF"); T(gl, 46, 12, "Sending and the map editor need a computer. Squads build best on a computer; you can move players here.", { size: 13.5, color: W.fg, w: 296, lh: 1.4 });
mUrl(b, PLAN_URL + "/f/raven-kestrel-ridge");
return b.name;
