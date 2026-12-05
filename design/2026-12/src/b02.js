// @page 05 · Briefing, maps, comms
// B02 Briefing, player view (desktop): only the sections this player may read; changes since last visit are marked.
const b = board("B02 · Briefing, player view — desktop 1440", 1540, 0, 1440, 1000);
pHeader(b, { user: ["VR", "VIPER"] });
const c = pSide(b, "Briefing", { items: NAV_LEADER, goLive: false, status: "Published", statusKind: "open" });
pTitle(c, "Briefing", null);
T(c, 40, 72, "Task Force Raven · updated Dec 5 · 2 sections changed since your last visit", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 120, 30, "Print", { kind: "ghost", w: 120, icon: "file" });
// table of contents
const toc = G(c, "contents", 40, 120, 240, 600, null);
kicker(toc, 0, 0, "Contents");
BRIEF.forEach(([t], i) => { const on = t === "Mission (OPORD)"; T(toc, 12, 30 + i * 36, t, { size: 14, weight: on ? 700 : 500, color: on ? W.fg : W.muted, w: 180 }); if (on) R(toc, 0, 30 + i * 36, 3, 20, W.accent, { r: 1.5 });
  if (t === "Mission (OPORD)" || t === "Schedule") { E(toc, 160, 36 + i * 36, 8, 8, W.accent); T(toc, 172, 31 + i * 36, "changed", { size: 11.5, color: LINK }); } });
// article
const ar = G(c, "article", 312, 116, 760, 860, null);
const sec = (y, title, changed, bodyFn) => { T(ar, 0, y, title, { size: 22, weight: 700, color: W.fg }); if (changed) chip(ar, tw(title, 22, 700) + 16, y + 4, title === "Schedule" ? "Changed Dec 5" : "Changed Dec 3", "open", { size: 10.5 }); return bodyFn(y + 42); };
let y = sec(0, "Situation", false, y0 => { T(ar, 0, y0, "Red Cell has held the town of Kestrel for two weeks and runs patrols on the ridge road at night. Task Force Raven arrives Saturday morning at its staging area.", { size: 15, color: W.fg, w: 720, lh: 1.6 }); return y0 + 96; });
y = sec(y, "Mission (OPORD)", true, y0 => { T(ar, 0, y0, "Hold Kestrel Ridge (OBJ HAMMER) from game start, Saturday 09:00, until ENDEX Sunday 13:00. Deny the enemy use of the ridge road.", { size: 15, color: W.fg, w: 720, lh: 1.6 });
  ["Each radio relay held at the top of the hour: 1 point", "OBJ HAMMER held at ENDEX: 10 points", "Marshals decide ties"].forEach((l, i) => T(ar, 0, y0 + 64 + i * 26, "•  " + l, { size: 15, color: W.fg }));
  const a = G(ar, "attachment", 0, y0 + 150, 360, 48, W.panel, { r: 8, stroke: W.line }); IC(a, "file", 12, 14, 20, W.muted); TC(a, 42, 0, 48, "Scoring-sheet.pdf · 220 KB", { size: 13.5, color: W.fg }); rlink(a, 344, 15, "Open", { size: 14 });
  return y0 + 226; });
y = sec(y, "Schedule", true, y0 => { const rows = [["Sat 06:30", "Gate opens, chrono"], ["Sat 08:30", "Safety brief (all)"], ["Sat 09:00", "Game starts"], ["Sat 19:00", "Night op until 23:00"], ["Sun 13:00", "Game ends (ENDEX)"]];
  rows.forEach(([t, e], i) => { T(ar, 0, y0 + i * 30, t, { size: 14.5, weight: 600, color: W.fg, font: MONO }); T(ar, 120, y0 + i * 30, e, { size: 15, color: W.fg }); }); return y0 + 170; });
return b.name;
