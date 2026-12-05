// @page 04 · Event workspace
// E02 Event overview on a phone (organizer). Same content as E01, one column; tabs scroll sideways.
const b = board("E02 · Event overview — mobile 390", 1540, 0, 390, 1160);
let y = mHeader(b);
const hd = G(b, "event title", 0, y, 390, 92, W.bg);
T(hd, 16, 14, EV.name, { size: 20, weight: 800, color: W.fg }); T(hd, 16, 42, EV.date + " · Kestrel Ranch", { size: 13, color: W.muted });
chip(hd, 16, 64, "Published", "open", { dot: true });
y = mTabs(b, y + 92, ["Overview", "Roster", "Requests", "Units", "Briefing", "Maps"], "Overview");
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const st = [["Registered", "312", "of 400"], ["Assigned", "268", "44 to go"], ["Requests", "3", "waiting"], ["Event in", "7 d", "Dec 12, 07:00"]];
st.forEach(([l, v, s], i) => { const k = card(c, 16 + (i % 2) * 183, 16 + Math.floor(i / 2) * 100, 175, 88, { name: "stat: " + l });
  kicker(k, 14, 12, l, { size: 10.5 }); T(k, 14, 30, v, { size: 24, weight: 800, color: W.fg }); T(k, 14, 62, s, { size: 12, color: i === 2 ? W.warn : W.muted }); });
const rc = card(c, 16, 224, 358, 470, { name: "readiness" });
T(rc, 16, 16, "Ready to go live?", { size: 16, weight: 700, color: W.fg }); T(rc, 16, 40, "Required items done · 2 to look at", { size: 13, color: W.muted });
const it = [["Event details", "done"], ["Sides and factions", "done"], ["Roster: 44 not assigned", "warn"], ["Factions & units", "done"], ["Briefing", "done"], ["Map: AO boundary", "done"], ["Map: base layer", "done"], ["Radio plan: 1 conflict", "warn"]];
it.forEach(([t, s], i) => { const ry = 72 + i * 46; const col = s === "done" ? W.ok : s === "warn" ? W.warn : W.err;
  IC(rc, s === "done" ? "check" : "warn", 16, ry + 12, 18, col, 2.4); TC(rc, 46, ry, 46, t, { size: 14.5, color: s === "done" ? W.fg : col, weight: s === "done" ? 400 : 600 });
  IC(rc, "chevRight", 358 - 34, ry + 14, 16, W.muted); if (i < it.length - 1) hr(rc, 46, ry + 45, 296); });
const gl = G(c, "go live", 16, 710, 358, 50, W.accent, { r: 10 }); IC(gl, "play", 104, 15, 20, "#FFFFFF"); TC(gl, 132, 0, 50, "Review go-live", { size: 15.5, weight: 700, color: "#FFFFFF" });
T(c, 16, 772, "Drawing the AO and the hierarchy works best on a computer.", { size: 12.5, color: W.muted, w: 358, align: "center" });
mUrl(b, PLAN_URL + "/e/kestrel-ridge");
return b.name;
