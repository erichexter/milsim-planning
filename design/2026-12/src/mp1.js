// @page 05 · Briefing, maps, comms
// MP1 Map (Raven): the AO BARON drew from the event's field map, the base layer, Raven's points and zones,
// plus files and links players read on the web. Planning is online-only: no offline download here.
const b = board("MP1 · Map (Raven) — desktop 1440", 0, 1200, 1440, 1060);
pHeader(b);
const c = pSide(b, "Map");
pTitle(c, "Map", null);
T(c, 40, 72, "Raven's map goes to Raven's game in BLUFOR Tracking; players download it there for the field. You drew the AO from the event's field map.", { size: 14.5, color: W.muted, w: 1000 });
// event map card
const em = card(c, 40, 120, 1112, 430, { name: "event map (to Tracking)" });
T(em, 24, 20, "Raven's map", { size: 17, weight: 700, color: W.fg }); chip(em, 150, 22, "Goes to Raven's game", "lime");
wBtn(em, 1112 - 24 - 170, 16, "Open map editor", { w: 170, icon: "edit" });
const mp = G(em, "map preview", 24, 64, 560, 342, null, { r: 10, stroke: W.line });
aerial(mp, 0, 0, 560, 342, 21); aoOverlay(mp, 0, 0, 560, 342, { cell: 70 });
objective(mp, 380, 100, "CP1"); objective(mp, 170, 250, "CP2"); objective(mp, 430, 240, "CP3");
const fob = G(mp, "poi: FOB North (Raven only)", 120, 70, 70, 22, FX.bluBg, { r: 6, stroke: FX.blu }); TC(fob, 0, 0, 22, "FOB N", { size: 11, weight: 700, color: FX.bluFg, w: 70, align: "center" });
const rows = [["AO boundary", "Drawn by you, traced over kestrel-field-map.pdf · 2.4 km²", "ok"], ["Base layer", "Satellite · test passed (13, 16)", "ok"],
  ["Zoom range", "13 – 16 · " + PACK.tiles + ", " + PACK.size + " per phone", "ok"], ["Points and zones", "9 points, 2 zones · 1 leaders-only point stays in Planning", "ok"], ["Grid", "Military grid (MGRS-style), labels on", "ok"]];
rows.forEach(([t, s, st], i) => { const ry = 70 + i * 66; IC(em, "check", 608, ry + 4, 18, W.ok, 2.4); T(em, 636, ry, t, { size: 14.5, weight: 600, color: W.fg }); T(em, 636, ry + 22, s, { size: 13, color: W.muted, w: 440, lh: 1.4 }); if (i < rows.length - 1) hr(em, 636, ry + 58, 452); });
// files and links
T(c, 40, 574, "Files and links for Raven", { size: 17, weight: 700, color: W.fg });
wBtn(c, 1152 - 130, 568, "Add link", { kind: "ghost", w: 130, icon: "link" });
const files = [["file", "Kestrel field map (print).pdf", "PDF · 4.2 MB · from the event's site · in Tracking", "Hide"], ["image", "Night op sector sketch.png", "PNG · 1.1 MB · everyone on Raven · in Tracking", "Remove"], ["layers", "Kestrel AO overlay.kmz", "KMZ · 38 KB · everyone on Raven · for Google Earth", "Remove"], ["link", "CalTopo team map", "Link · Raven leaders only · open, then Add to my maps", "Remove"]];
files.forEach(([ic, n, s, a], i) => { const r = card(c, 40, 612 + i * 66, 760, 56, { name: "file: " + n }); IC(r, ic, 18, 18, 20, W.muted); T(r, 52, 9, n, { size: 14.5, weight: 600, color: W.fg }); T(r, 52, 31, s, { size: 12.5, color: W.muted }); rlink(r, 744, 18, a, { size: 14, color: W.err }); });
dropzone(c, 816, 612, 336, 254, "Drop files to add", "PDF, PNG, JPG, KMZ · up to 25 MB");
note(c, 40, 892, 1112, "Files marked “in Tracking” go into Raven's Event briefing in BLUFOR Tracking, where players can open them without signal. Other files and links are for reading and printing before the event.", "info");
newWork(c, 40, 950, "EVENT BRIEFING FILES: NEW TRACKING WORK");
return b.name;
