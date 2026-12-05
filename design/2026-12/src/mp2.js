// @page 05 · Briefing, maps, comms
// MP2 Map editor. Planning EMBEDS BLUFOR Tracking web's existing editor (apps/web Editor.tsx + BaseLayerPanel.tsx,
// extracted to a shared package with a Planning storage adapter) — no second editor (Q6). Tools and point/zone types
// are Tracking's (IconType, ZoneType in services/FieldCoord.Api/Gameplan.cs). Path A: the AO, base map and shared points
// were drawn by BARON from the event's field map; BARON adds Raven's points and zones inside the AO.
// Planning adds the offline-pack check against Tracking's limits (B3, M6).
const b = board("MP2 · Map editor, Raven's AO and points — desktop 1440", 1540, 1200, 1440, 960);
pHeader(b);
const top = 56;
const sub = G(b, "editor subhead", 0, top, 1440, 52, W.panel); hr(sub, 0, 51, 1440);
IC(sub, "chevLeft", 20, 16, 20, W.fg); T(sub, 48, 15, "Map · Task Force Raven · " + EV.name, { size: 15, weight: 700, color: W.fg });
T(sub, 1440 - 24 - 200 - 12 - 240, 17, "Saved 10:42 · saves as you go", { size: 13, color: W.muted, w: 240, align: "right" }); wBtn(sub, 1440 - 24 - 200, 8, "Done", { w: 200, h: 36 });
const tools = G(b, "tools", 0, top + 52, 360, 960 - top - 52, W.bg); R(tools, 359, 0, 1, 900, W.line);
wLabel(tools, 16, 12, "Base layer"); const lk = wSelect(tools, 16, 32, 328, "Kestrel drone survey (tile URL)", {}); IC(lk, "link", 270, 9, 18, W.muted);
T(tools, 16, 74, "You drew the AO from the event's field map (PDF). Base layer: Satellite, Topo, or a tile URL.", { size: 12, color: W.muted, w: 328, lh: 1.45 });
const bl = wPanel(tools, 16, 132, 328, 106, "Tile test", { badge: "PASSED" });
T(bl, 14, 42, "One tile at the AO center loaded at zoom 13 and 18 (Dec 3, 10:40). Map credit: “Kestrel Ranch drone survey”.", { size: 12.5, color: W.fg, w: 300, lh: 1.4 });
const zr = wPanel(tools, 16, 250, 328, 132, "Zoom range (Tracking offline pack)", {});
T(zr, 14, 44, "13", { size: 14, weight: 700, color: W.fg, font: MONO }); T(zr, 300, 44, "18", { size: 14, weight: 700, color: W.fg, font: MONO });
R(zr, 52, 52, 228, 4, W.accent, { r: 2 }); E(zr, 46, 46, 16, 16, "#FFFFFF"); E(zr, 272, 46, 16, 16, "#FFFFFF");
T(zr, 14, 78, PACK.tiles + " · " + PACK.size + " per phone. Tracking warns above 12,000 tiles and refuses above 40,000. Highest zoom is 18.", { size: 12.5, color: W.muted, w: 300, lh: 1.4 });
const poi = wPanel(tools, 16, 394, 328, 360, "Raven points (9) and zones (2)", {});
const types = [["FOB North", "Fob · everyone on Raven", FX.blu], ["Rally Hammer", "Rally · everyone on Raven", FX.blu], ["Cache 1", "Cache · leaders only", W.warn], ["CP1 Relay", "Objective · event point", W.muted], ["Medic tent", "Medic · event point", W.muted], ["Raven staging", "Zone: Spawn · everyone on Raven", FX.blu], ["Out of play: barn", "Zone · event point", W.muted]];
types.forEach(([n, t, col], i) => { const ry = 42 + i * 40; E(poi, 14, ry + 6, 12, 12, col); T(poi, 36, ry, n, { size: 13.5, weight: 600, color: W.fg }); T(poi, 36, ry + 18, t, { size: 12, color: W.muted }); IC(poi, "dots", 296, ry + 4, 18, W.muted); });
wBtn(poi, 14, 360 - 44, "Add point", { sm: true, kind: "ghost", w: 120, icon: "plus" });
T(tools, 16, 770, "Grid: Military (MGRS-style) · Routes: 0", { size: 12.5, color: W.muted });
const map = G(b, "map", 360, top + 52, 1080, 960 - top - 52, "#3B3F36");
aerial(map, 0, 0, 1080, 852, 21); aoOverlay(map, 0, 0, 1080, 852, { cell: 110 });
objective(map, 740, 230, "CP1"); objective(map, 330, 600, "CP2"); objective(map, 830, 590, "CP3");
[["FOB N", 240, 170, FX.blu, FX.bluBg, FX.bluFg], ["Rally H", 600, 470, FX.blu, FX.bluBg, FX.bluFg]].forEach(([l, x, y, s, bg, fg]) => { const g = G(map, "poi: " + l, x, y, 72, 24, bg, { r: 6, stroke: s, sw: 1.5 }); TC(g, 0, 0, 24, l, { size: 12, weight: 700, color: fg, w: 72, align: "center" }); });
const tb = G(map, "draw tools (Tracking editor)", 16, 16, 48, 244, "#FFFFFF", { r: 8 });
["move", "poly", "layers", "pin", "share"].forEach((ic, i) => { if (i === 3) R(tb, 4, 4 + i * 48, 40, 40, "#DCE6FF", { r: 6 }); IC(tb, ic, 12, 12 + i * 48, 24, i === 3 ? "#2C63E0" : "#333333"); });
mapZoom(map, 1080 - 52);
const pop = G(map, "new point popover", 470, 300, 300, 268, W.panel, { r: 10, stroke: W.line });
T(pop, 16, 14, "New point", { size: 15, weight: 700, color: W.fg });
wInput(pop, 16, 40, "Name", { w: 268, value: "Water point", focus: true });
T(pop, 16, 102, "Type", { size: 13, weight: 500, color: W.muted }); wSelect(pop, 16, 122, 268, "Rally");
T(pop, 16, 166, "Who sees it", { size: 13, weight: 500, color: W.muted }); wSelect(pop, 16, 186, 268, "Everyone on Raven");
wBtn(pop, 16, 230, "Add", { sm: true, w: 70, h: 30 }); wBtn(pop, 94, 230, "Cancel", { sm: true, kind: "ghost", w: 80, h: 30 });
E(map, 610, 584, 16, 16, W.accent, { stroke: "#FFFFFF", sw: 3 });
attribution(map, 1080 - 330, 852 - 36, "Imagery © Kestrel Ranch drone survey", { w: 310 });
return b.name;
