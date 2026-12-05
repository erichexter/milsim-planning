// @page 05 · Briefing, maps, comms
// MP2 Map editor: AO boundary, points of interest and the zoom range the Tracking offline pack will use.
// Same editor component as BLUFOR Tracking's web Editor (design/1.0.2 W01–W04), inside the Planning chrome.
const b = board("MP2 · Map editor (AO, POIs, zoom range) — desktop 1440", 1540, 1200, 1440, 960);
pHeader(b);
const top = 56;
const sub = G(b, "editor subhead", 0, top, 1440, 52, W.panel); hr(sub, 0, 51, 1440);
IC(sub, "chevLeft", 20, 16, 20, W.fg); T(sub, 48, 15, "Maps · " + EV.name, { size: 15, weight: 700, color: W.fg });
chip(sub, 1440 - 24 - 200 - 12 - 150, 15, "Saved 10:42", "ok", { w: 130 }); wBtn(sub, 1440 - 24 - 200, 8, "Done", { w: 200, h: 36 });
const tools = G(b, "tools", 0, top + 52, 360, 960 - top - 52, W.bg); R(tools, 359, 0, 1, 900, W.line);
wLabel(tools, 16, 16, "Base layer"); wSelect(tools, 16, 36, 328, "Kestrel drone survey (Nov 2026)");
const ao = wPanel(tools, 16, 88, 328, 96, "AO boundary", { badge: "SET" });
T(ao, 14, 44, "6 points · 2.4 km²", { size: 13.5, color: W.fg }); link(ao, 14, 66, "Redraw", { size: 13.5 }); link(ao, 90, 66, "Import KML", { size: 13.5 });
const zr = wPanel(tools, 16, 196, 328, 150, "Zoom range (Tracking offline pack)", {});
T(zr, 14, 44, "13", { size: 14, weight: 700, color: W.fg, font: MONO }); T(zr, 300, 44, "19", { size: 14, weight: 700, color: W.fg, font: MONO });
R(zr, 52, 52, 228, 4, W.accent, { r: 2 }); E(zr, 46, 46, 16, 16, "#FFFFFF"); E(zr, 272, 46, 16, 16, "#FFFFFF");
T(zr, 14, 80, "Pack size ≈ 180 MB for this AO. Over 500 MB, phones may refuse the download.", { size: 12.5, color: W.muted, w: 300, lh: 1.4 });
const poi = wPanel(tools, 16, 358, 328, 404, "Points of interest", { badge: "12" });
const types = [["FOB North", "Spawn / FOB", FX.blu], ["FOB South", "Spawn / FOB", FX.red], ["CP1 · Relay", "Objective", "#B8322A"], ["CP2 · Relay", "Objective", "#B8322A"], ["CP3 · Relay", "Objective", "#B8322A"], ["Medic tent", "Medic", W.ok], ["Gate / chrono", "Admin", W.warn], ["Parking", "Admin", W.warn]];
types.forEach(([n, t, col], i) => { const ry = 42 + i * 40; E(poi, 14, ry + 6, 12, 12, col); T(poi, 36, ry, n, { size: 13.5, weight: 600, color: W.fg }); T(poi, 36, ry + 18, t, { size: 12, color: W.muted }); IC(poi, "dots", 296, ry + 4, 18, W.muted); });
wBtn(poi, 14, 404 - 44, "Add point", { sm: true, kind: "ghost", w: 120, icon: "plus" });
const map = G(b, "map", 360, top + 52, 1080, 960 - top - 52, "#3B3F36");
aerial(map, 0, 0, 1080, 852, 21); aoOverlay(map, 0, 0, 1080, 852, { cell: 110 });
objective(map, 740, 230, "CP1"); objective(map, 330, 600, "CP2"); objective(map, 830, 590, "CP3");
[["FOB N", 240, 170, FX.blu, FX.bluBg, FX.bluFg], ["FOB S", 760, 720, FX.red, FX.redBg, FX.redFg]].forEach(([l, x, y, s, bg, fg]) => { const g = G(map, "poi: " + l, x, y, 72, 24, bg, { r: 6, stroke: s, sw: 1.5 }); TC(g, 0, 0, 24, l, { size: 12, weight: 700, color: fg, w: 72, align: "center" }); });
const tb = G(map, "draw tools", 16, 16, 48, 196, "#FFFFFF", { r: 8 });
["move", "poly", "pin", "text"].forEach((ic, i) => { if (i === 2) R(tb, 4, 4 + i * 48, 40, 40, "#DCE6FF", { r: 6 }); IC(tb, ic, 12, 12 + i * 48, 24, i === 2 ? "#2C63E0" : "#333333"); });
mapZoom(map, 1080 - 52);
const pop = G(map, "new point popover", 470, 330, 280, 214, W.panel, { r: 10, stroke: W.line });
T(pop, 16, 14, "New point", { size: 15, weight: 700, color: W.fg });
wInput(pop, 16, 40, "Name", { w: 248, value: "Water point", focus: true }); wSelect(pop, 16, 116, 248, "Type: Admin");
wBtn(pop, 16, 168, "Add", { sm: true, w: 70, h: 30 }); wBtn(pop, 94, 168, "Cancel", { sm: true, kind: "ghost", w: 80, h: 30 });
E(map, 600, 548, 16, 16, W.accent, { stroke: "#FFFFFF", sw: 3 });
attribution(map, 1080 - 330, 852 - 36, "Imagery © Kestrel Ranch drone survey", { w: 310 });
return b.name;
