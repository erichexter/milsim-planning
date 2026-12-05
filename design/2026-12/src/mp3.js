// @page 05 · Briefing, maps, comms
// MP3 Maps, player view on a phone: read the map and files now; for the field, open the event in BLUFOR Tracking.
const b = board("MP3 · Map, player view (Raven) — mobile 390", 3080, 1200, 390, 960);
let y = mHeader(b, { back: true, title: "Map", sub: "Raven · " + EV.name, user: ["VR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82 - 60, W.bg);
const mp = G(c, "event map preview", 16, 16, 358, 220, null, { r: 12, stroke: W.line });
aerial(mp, 0, 0, 358, 220, 21); aoOverlay(mp, 0, 0, 358, 220, { cell: 60 }); objective(mp, 240, 70, "CP1"); objective(mp, 110, 160, "CP2");
const tk = card(c, 16, 252, 358, 150, { name: "use Tracking in the field", fill: "#142A20", stroke: "#24563D" });
iconTile(tk, 16, 16, "map", LIME, BRAND_BG, 40); T(tk, 68, 16, "In the field: BLUFOR Tracking", { size: 15, weight: 700, color: W.fg, w: 274 });
T(tk, 68, 40, "Raven opens there when BARON sends it, and we email you. Sign in with this account and download the map before you drive out.", { size: 13, color: W.fg, w: 274, lh: 1.45 });
wBtn(tk, 16, 102, "Get BLUFOR Tracking", { w: 326, h: 36, icon: "download" });
kicker(c, 16, 424, "Files from Raven's leaders"); T(c, 16, 640, "Files for Tracking also open offline there (new Tracking work). In Facebook's browser, tap ⋯ › Open in Safari or Chrome to save one.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
const files = [["file", "Kestrel field map (print).pdf", "PDF · 4.2 MB · also in Tracking"], ["image", "Night op sector sketch.png", "PNG · 1.1 MB · also in Tracking"], ["layers", "Kestrel AO overlay.kmz", "KMZ · for Google Earth"]];
files.forEach(([ic, n, s], i) => { const r = G(c, "file: " + n, 0, 448 + i * 60, 390, 60, null); IC(r, ic, 16, 19, 22, W.muted); T(r, 52, 10, n, { size: 14.5, weight: 600, color: W.fg, w: 290 }); T(r, 52, 32, s, { size: 12.5, color: W.muted }); IC(r, "chevRight", 354, 21, 18, W.muted); hr(r, 52, 59, 338); });
mPlayerTabs(b, "Map");
mUrl(b, PLAN_URL + "/f/raven-kestrel-ridge/map");
return b.name;
