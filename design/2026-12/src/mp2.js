// @page 05 · Briefing, maps, comms
// MP2 Map editor. Planning EMBEDS BLUFOR Tracking web's existing editor (apps/web Editor.tsx + BaseLayerPanel.tsx,
// extracted to a shared package with a Planning storage adapter) — no second editor (Q6). Tools and point/zone types
// are Tracking's (IconType, ZoneType in services/FieldCoord.Api/Gameplan.cs). Path A: the AO, base map and shared points
// were drawn by BARON. Review 2 M9: Satellite by default, and the event's PDF map as a Planning-only trace layer
// (Planning converts the PDF to tiles; it is never sent). M10: point audiences are Tracking's (faction, platoon,
// squad); "Leaders" stays in Planning. Minor 21: Satellite packs stop at zoom 16.
// Planning adds the offline-pack check against Tracking's limits (B3, M6).
const b = board("MP2 · Map editor, Raven's AO and points — desktop 1440", 1540, 1200, 1440, 960);
pHeader(b);
const top = 56;
const sub = G(b, "editor subhead", 0, top, 1440, 52, W.panel); hr(sub, 0, 51, 1440);
IC(sub, "chevLeft", 20, 16, 20, W.fg); T(sub, 48, 15, "Map · Task Force Raven · " + EV.name, { size: 15, weight: 700, color: W.fg });
T(sub, 1440 - 24 - 200 - 12 - 240, 17, "Saved 10:42 · saves as you go", { size: 13, color: W.muted, w: 240, align: "right" }); wBtn(sub, 1440 - 24 - 200, 8, "Done", { w: 200, h: 36 });
const tools = G(b, "tools", 0, top + 52, 360, 960 - top - 52, W.bg); R(tools, 359, 0, 1, 900, W.line);
wLabel(tools, 16, 12, "Base layer"); wSelect(tools, 16, 32, 328, "Satellite");
T(tools, 16, 74, "Satellite or Topo. A tile URL you own also works.", { size: 12, color: W.muted, w: 328 });
const tr = wPanel(tools, 16, 100, 328, 132, "Trace layer · Planning only", { badge: "NOT SENT" });
T(tr, 14, 40, "field-map.pdf · 3 of 3 pins placed", { size: 12.5, color: W.fg, w: 300 });
T(tr, 14, 62, "Opacity", { size: 12, color: W.muted }); R(tr, 70, 68, 200, 4, W.line, { r: 2 }); R(tr, 70, 68, 100, 4, W.accent, { r: 2 }); E(tr, 162, 62, 16, 16, "#FFFFFF"); T(tr, 282, 62, "50%", { size: 12, color: W.fg, font: MONO });
newWork(tr, 14, 96, "PLANNING WORK: PDF TO TILES, TRACE ONLY");
const bl = wPanel(tools, 16, 244, 328, 78, "Tile test", { badge: "PASSED" });
T(bl, 14, 40, "AO center loaded at zoom 13 and 16 (Dec 3, 10:40).", { size: 12.5, color: W.fg, w: 300 });
const zr = wPanel(tools, 16, 334, 328, 104, "Zoom range (Tracking offline pack)", {});
T(zr, 14, 42, "13", { size: 14, weight: 700, color: W.fg, font: MONO }); T(zr, 300, 42, "16", { size: 14, weight: 700, color: W.fg, font: MONO });
R(zr, 52, 50, 228, 4, W.accent, { r: 2 }); E(zr, 46, 44, 16, 16, "#FFFFFF"); E(zr, 272, 44, 16, 16, "#FFFFFF");
T(zr, 14, 70, PACK.tiles + " · " + PACK.size + " per phone. Satellite packs stop at zoom 16.", { size: 12, color: W.muted, w: 300 });
const poi = wPanel(tools, 16, 450, 328, 360, "Raven points (9) and zones (2)", {});
const types = [["FOB North", "Fob · everyone on Raven", FX.blu], ["Rally Hammer", "Rally · everyone on Raven", FX.blu], ["Cache 1", "Cache · leaders · not sent", W.warn], ["CP1 Relay", "Objective · everyone on Raven", W.muted], ["Medic tent", "Medic · everyone on Raven", W.muted], ["Raven staging", "Zone: Spawn · everyone on Raven", FX.blu], ["Out of play: barn", "Zone: Out of play · everyone on Raven", W.muted]];
types.forEach(([n, t, col], i) => { const ry = 42 + i * 40; E(poi, 14, ry + 6, 12, 12, col); T(poi, 36, ry, n, { size: 13.5, weight: 600, color: W.fg }); T(poi, 36, ry + 18, t, { size: 12, color: W.muted }); IC(poi, "dots", 296, ry + 4, 18, W.muted); });
wBtn(poi, 14, 360 - 44, "Add point", { sm: true, kind: "ghost", w: 120, icon: "plus" });
T(tools, 16, 822, "Grid: Military (MGRS-style) · Routes: 0", { size: 12.5, color: W.muted });
const map = G(b, "map", 360, top + 52, 1080, 960 - top - 52, "#3B3F36");
aerial(map, 0, 0, 1080, 852, 21); aoOverlay(map, 0, 0, 1080, 852, { cell: 110 });
const trc = G(map, "trace layer (PDF, 50%)", 150, 120, 640, 560, null); R(trc, 0, 0, 640, 560, "#FFFFFF", { op: 0.12, stroke: "#FFFFFF", sw: 1.5, dash: true }); T(trc, 10, 8, "kestrel-field-map.pdf · 50% · Planning only", { size: 12, weight: 600, color: "#FFFFFF" });
objective(map, 740, 230, "CP1"); objective(map, 330, 600, "CP2"); objective(map, 830, 590, "CP3");
[["FOB N", 240, 170, FX.blu, FX.bluBg, FX.bluFg], ["Rally H", 600, 470, FX.blu, FX.bluBg, FX.bluFg]].forEach(([l, x, y, s, bg, fg]) => { const g = G(map, "poi: " + l, x, y, 72, 24, bg, { r: 6, stroke: s, sw: 1.5 }); TC(g, 0, 0, 24, l, { size: 12, weight: 700, color: fg, w: 72, align: "center" }); });
const tb = G(map, "draw tools (Tracking editor)", 16, 16, 48, 244, "#FFFFFF", { r: 8 });
["move", "poly", "layers", "pin", "share"].forEach((ic, i) => { if (i === 3) R(tb, 4, 4 + i * 48, 40, 40, "#DCE6FF", { r: 6 }); IC(tb, ic, 12, 12 + i * 48, 24, i === 3 ? "#2C63E0" : "#333333"); });
mapZoom(map, 1080 - 52);
const pop = G(map, "new point popover", 470, 300, 300, 304, W.panel, { r: 10, stroke: W.line });
T(pop, 16, 14, "New point", { size: 15, weight: 700, color: W.fg });
wInput(pop, 16, 40, "Name", { w: 268, value: "Water point", focus: true });
T(pop, 16, 102, "Type", { size: 13, weight: 500, color: W.muted }); wSelect(pop, 16, 122, 268, "Rally");
T(pop, 16, 166, "Who sees it", { size: 13, weight: 500, color: W.muted }); wSelect(pop, 16, 186, 268, "Everyone on Raven");
T(pop, 16, 226, "Everyone on Raven, a platoon or a squad. \"Leaders\" stays in Planning.", { size: 11.5, color: W.muted, w: 268, lh: 1.35 });
wBtn(pop, 16, 262, "Add", { sm: true, w: 70, h: 30 }); wBtn(pop, 94, 262, "Cancel", { sm: true, kind: "ghost", w: 80, h: 30 });
E(map, 610, 636, 16, 16, W.accent, { stroke: "#FFFFFF", sw: 3 });
attribution(map, 1080 - 330, 852 - 36, "Imagery © satellite provider", { w: 310 });
return b.name;
