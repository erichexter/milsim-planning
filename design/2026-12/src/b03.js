// @page 05 · Briefing, maps, comms
// B03 Briefing, player view on a phone: sections as an accordion; the changed ones are flagged and open.
const b = board("B03 · Briefing, player view — mobile 390", 3080, 0, 390, 960);
let y = mHeader(b, { back: true, title: "Briefing", sub: EV.name, user: ["VR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82 - 60, W.bg);
T(c, 16, 14, "Task Force Raven · 2 sections changed", { size: 13, color: W.muted });
const secs = BRIEF.filter(s => s[1] !== "Red Cell");
let sy = 42; secs.forEach(([t], i) => { const open = t === "Raven: mission"; const changed = t === "Raven: mission" || t === "Schedule";
  const h = open ? 270 : 52; const k = card(c, 16, sy, 358, h, { name: "section: " + t, r: 10 });
  T(k, 16, 15, t, { size: 15, weight: 700, color: W.fg, w: 250 }); if (changed) E(k, 358 - 52, 22, 8, 8, W.accent); IC(k, open ? "chevDown" : "chevRight", 358 - 34, 16, 18, W.muted);
  if (open) { T(k, 16, 50, "Hold Kestrel Ridge (OBJ HAMMER) from game start, Sat 09:00, until ENDEX Sun 13:00. Deny the enemy the ridge road.", { size: 14.5, color: W.fg, w: 326, lh: 1.55 });
    ["Each relay held at the hour: 1 point", "OBJ HAMMER held at ENDEX: 10 points", "Marshals decide ties"].forEach((l, j) => T(k, 16, 140 + j * 24, "•  " + l, { size: 14, color: W.fg, w: 326 }));
    const a = G(k, "attachment", 16, 214, 326, 40, W.ink, { r: 8 }); IC(a, "file", 10, 10, 20, W.muted); TC(a, 38, 0, 40, "Scoring-sheet.pdf", { size: 13.5, color: W.fg }); }
  sy += h + 10; });
mPlayerTabs(b, "Briefing");
mUrl(b, PLAN_URL + "/e/kestrel-ridge/briefing");
return b.name;
