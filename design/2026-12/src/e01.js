// @page 04 · Event workspace
// E01 Event overview (organizer): readiness checklist toward Go live, registration numbers, recent activity.
const b = board("E01 · Event overview — desktop 1440", 0, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Overview");
let y = pTitle(c, EV.name, null);
T(c, 40, 72, EV.date + " · " + EV.where, { size: 14.5, color: W.muted });
wBtn(c, 1192 - 40 - 150, 30, "Player view", { kind: "ghost", w: 150, icon: "eye" });
wBtn(c, 1192 - 40 - 150 - 12 - 196, 30, "Copy sign-up link", { kind: "ghost", w: 196, icon: "link" });
y = 116;
// stats row
const stats = [["Registered", "312", "of 400 places", 312 / 400, W.accent], ["Assigned to a squad", "268", "44 not assigned yet", 268 / 312, W.ok],
  ["Change requests", "3", "waiting for you", 0, W.warn], ["Days to the event", "7", "Sat Dec 12, gate 06:30", 0, W.accent]];
const sw = (1112 - 3 * 16) / 4;
stats.forEach(([l, v, s, f, col], i) => { const k = card(c, 40 + i * (sw + 16), y, sw, 128, { name: "stat: " + l });
  kicker(k, 20, 18, l); T(k, 20, 40, v, { size: 32, weight: 800, color: W.fg }); T(k, 20, 84, s, { size: 13, color: i === 2 ? W.warn : W.muted });
  if (f) bar(k, 20, 108, sw - 40, f, { color: col }); });
y += 128 + 24;
// readiness checklist
const rc = card(c, 40, y, 680, 624, { name: "readiness checklist" });
cardHead(rc, "Ready to send to Tracking?", { sub: "Sending creates one BLUFOR Tracking game per side. Required: times, a leader per side, the AO and a map that passes the tile test. The rest is recommended." });
const steps0 = [
  ["Event details", "Gate 06:30 · game Sat 09:00 – Sun 13:00 · Central time", "done", "Edit"],
  ["Sides", "Task Force Raven (leader BARON) · Red Cell (leader GHOST)", "done", "Edit"],
  ["Roster", "312 registered · 268 assigned · 44 not assigned", "warn", "Assign 44"],
  ["Factions & units", "9 platoons · 27 squads · 2nd Plt “Anvil” and 2-2 have no leader", "warn", "Fix"],
  ["Briefing", "8 sections, each with a side · 1 visible to both sides", "done", "Open"],
  ["Map: AO boundary", "Drawn Dec 3 · 2.4 km²", "done", "Open"],
  ["Map: base layer + pack", "Tile test passed · zoom 13–18 · " + PACK.tiles + ", " + PACK.size, "done", "Open"],
  ["Radio plan", "FRS 3 is used by both sides (Anvil, Red HQ)", "warn", "Fix"],
];
steps0.forEach(([t, s, st, a], i) => { const ry = 100 + i * 54;
  const col = st === "done" ? W.ok : st === "warn" ? W.warn : W.err;
  const dot = G(rc, "status: " + t, 20, ry + 8, 26, 26, st === "done" ? "#142A20" : st === "warn" ? "#2B2414" : "#2E1A1A", { r: 13 });
  IC(dot, st === "done" ? "check" : "warn", 5, 5, 16, col, 2.4);
  T(rc, 60, ry + 2, t, { size: 14.5, weight: 600, color: W.fg }); T(rc, 60, ry + 23, s, { size: 13, color: st === "done" ? W.muted : col, w: 470 });
  rlink(rc, 660, ry + 12, a);
  if (i < steps0.length - 1) hr(rc, 60, ry + 50, 600); });
const gl = G(rc, "go live row", 20, 100 + 8 * 54 + 12, 640, 52, "#142A20", { r: 10, stroke: "#24563D" });
IC(gl, "play", 16, 16, 20, W.ok); TC(gl, 46, 0, 52, "Required items done · 3 recommendations", { size: 14.5, weight: 700, color: W.ok });
wBtn(gl, 640 - 12 - 200, 8, "Review and send", { w: 200, h: 36 });
// right column: registration + activity
const rx = 40 + 680 + 16, rw = 1112 - 680 - 16;
const rg = card(c, rx, y, rw, 236, { name: "registration" });
cardHead(rg, "Registration", { action: "Manage" });
chip(rg, 20, 50, "Open", "live", { dot: true }); T(rg, 92, 52, "closes Dec 10, 23:59", { size: 13, color: W.muted });
const fr = [["Task Force Raven", 164, 200, FX.blu], ["Red Cell", 148, 200, FX.red]];
fr.forEach(([n, v, m, col], i) => { const fy = 92 + i * 56; T(rg, 20, fy, n, { size: 14, weight: 600, color: W.fg }); rlink(rg, rw - 20, fy, `${v} / ${m}`, { size: 13.5, color: W.muted, font: MONO, weight: 400 }); bar(rg, 20, fy + 26, rw - 40, v / m, { color: col }); });
T(rg, 20, 204, "Waitlist: 0 · Sign-up link opened 1,284 times", { size: 12.5, color: W.muted });
const ac = card(c, rx, y + 236 + 16, rw, 372, { name: "recent activity" });
cardHead(ac, "Recent activity", { action: "All" });
const acts = [["WREN asked to move to squad 1-2", "12 min ago", "inbox"], ["14 players registered", "today", "userPlus"], ["You published Raven: comms plan", "2 days ago", "book"],
  ["LYNX was made Squad leader, 2-1", "3 days ago", "shield"], ["Announcement sent to 298 players", "Dec 1", "mail"]];
acts.forEach(([t, w2, ic], i) => { const ay = 58 + i * 48; IC(ac, ic, 20, ay + 2, 18, W.muted); T(ac, 50, ay, t, { size: 13.5, color: W.fg, w: rw - 150 }); T(ac, rw - 20 - 90, ay, w2, { size: 12.5, color: W.muted, w: 90, align: "right" }); });
return b.name;
