// @page 02 · Family site + account
// M01 Family landing page: BLUFOR Planning + BLUFOR Tracking as one family, one account; replaces milsim-site.
const b = board("M01 · Family landing — desktop 1440", 0, 0, 1440, 2060);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 2004, W.bg);
const X = 160, Wd = 1120;
T(c, X, 90, "BLUFOR", { size: 15, weight: 800, color: LIME, ls: 2 });
T(c, X, 120, "Plan the event. Then play it.", { size: 56, weight: 800, color: W.fg, w: 900 });
T(c, X, 200, "BLUFOR Planning builds the roster, factions, briefing and maps on the web. On game day it goes live in BLUFOR Tracking, the field app that keeps working without signal. One account for both.", { size: 19, color: W.muted, w: 820, lh: 1.5 });
wBtn(c, X, 300, "Start planning, free", { w: 220, h: 48, size: 16 }); wBtn(c, X + 236, 300, "Get BLUFOR Tracking", { kind: "ghost", w: 220, h: 48, size: 16 });
const pc = [["BLUFOR Planning", "Web · before the event", "Rosters and CSV import, sign-up links, factions → platoons → squads, briefings per faction, maps and AO, radio plan, announcements.", ["Online, any browser", "For organizers, leaders and players"], "map", "#18213A", "#7FA6FF"],
  ["BLUFOR Tracking", "iPhone · Android · web · on game day", "Live map of your side, squads and orders, reports, TAK. Download the event map once; it works with no signal.", ["Works offline", "For everyone in the field"], "locate", "#1A2614", LIME]];
pc.forEach(([n, s, d, bul, ic, bg, col], i) => { const k = card(c, X + i * 568, 400, 552, 330, { name: "product: " + n });
  iconTile(k, 28, 28, ic, col, bg, 52); T(k, 96, 30, n, { size: 22, weight: 800, color: W.fg }); T(k, 96, 62, s, { size: 14, color: W.muted });
  T(k, 28, 112, d, { size: 15.5, color: W.fg, w: 496, lh: 1.55 }); bul.forEach((t, j) => { IC(k, "check", 28, 214 + j * 30, 18, W.ok, 2.4); T(k, 56, 212 + j * 30, t, { size: 14.5, color: W.fg }); });
  link(k, 28, 286, i === 0 ? "See Planning →" : "See Tracking →", { size: 15 }); });
// flow strip
T(c, X, 790, "How it fits together", { size: 28, weight: 800, color: W.fg });
const flowS = [["1", "Plan", "Create the event, open sign-up or import your CSV, build the units, write the briefing, draw the AO.", "Planning"], ["2", "Go live", "One click creates the game in Tracking: roster, units, map, orders, join links and gate QR.", "Planning → Tracking"], ["3", "Play", "Players download the map at home, scan in at the gate and play. Leaders see their side live.", "Tracking"]];
flowS.forEach(([n, t, d, tag], i) => { const k = card(c, X + i * 378, 846, 364, 240, { name: "step: " + t });
  const nb = G(k, "num", 24, 24, 36, 36, i === 1 ? "#1A2614" : W.ink, { r: 18 }); TC(nb, 0, 0, 36, n, { size: 16, weight: 800, color: i === 1 ? LIME : W.fg, w: 36, align: "center" });
  T(k, 76, 30, t, { size: 20, weight: 700, color: W.fg }); T(k, 24, 80, d, { size: 15, color: W.muted, w: 316, lh: 1.55 }); chip(k, 24, 196, tag, i === 0 ? "open" : i === 1 ? "lime" : "ok"); });
// planning features
T(c, X, 1146, "What Planning does", { size: 28, weight: 800, color: W.fg });
const feats = [["users", "Roster", "CSV import with column matching and checks, or a public sign-up link. Waitlist and approval."], ["layers", "Factions and units", "Drag players into squads. Team-mates stay together. Leaders see it read-only."], ["book", "Briefing", "Sections per faction or for leaders only. Players see what changed."],
  ["map", "Maps", "AO, points and base layer in the same editor Tracking uses. Files and links for reading."], ["radio", "Radio plan", "Nets per unit, conflict and band checks, change log, JSON export."], ["mail", "Announcements", "Email everyone, one side or the leaders, with delivery results."]];
feats.forEach(([ic, t, d], i) => { const fx = X + (i % 3) * 378, fy = 1206 + Math.floor(i / 3) * 190; iconTile(c, fx, fy, ic, W.fg, W.panel, 44); T(c, fx, fy + 60, t, { size: 18, weight: 700, color: W.fg }); T(c, fx, fy + 90, d, { size: 14.5, color: W.muted, w: 340, lh: 1.5 }); });
const pr = card(c, X, 1620, Wd, 180, { name: "pricing" });
T(pr, 32, 32, "Free during beta", { size: 26, weight: 800, color: W.fg }); T(pr, 32, 76, "Planning and Tracking are free while in beta. Paid plans for large events will come later; you will get 30 days' notice before anything costs money.", { size: 15.5, color: W.muted, w: 720, lh: 1.5 });
wBtn(pr, Wd - 32 - 220, 64, "Start planning, free", { w: 220, h: 48, size: 16 });
hr(c, X, 1860, Wd); wedge(c, X, 1890, 28); T(c, X + 40, 1894, "BLUFOR · Planning · Tracking", { size: 14, weight: 700, color: W.fg });
T(c, X + Wd - 420, 1895, "Docs · Privacy · Terms · Support · © 2026 Hexception", { size: 13.5, color: W.muted, w: 420, align: "right" });
return b.name;
