// @page 04 · Event workspace
// R06 Roster on a phone (organizer): search, filter chips, rows; tap a row = player sheet (move, role).
const b = board("R06 · Roster — mobile 390", 7700, 1200, 390, 844);
let y = mHeader(b, { back: true, title: "Roster", sub: EV.name });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
search(c, 16, 14, 358, "Search name, callsign, club");
let cx = 16; [["All 312", true], ["Not assigned 44", false], ["Raven", false], ["Red Cell", false]].forEach(([t, on]) => { const w = tw(t, 13.5, 600) + 28;
  const g = G(c, "filter chip: " + t, cx, 64, w, 32, on ? "#18213A" : W.panel, { r: 16, stroke: on ? W.accent : W.line }); TC(g, 0, 0, 32, t, { size: 13.5, weight: 600, color: on ? "#7FA6FF" : W.fg, w, align: "center" }); cx += w + 8; });
PLAYERS.slice(0, 8).forEach((r, i) => { const ry = 112 + i * 64; const row = G(c, "row: " + r[2], 0, ry, 390, 64, null);
  ini(row, 16, 14, r[2].slice(0, 2), 36, r[4] === "red" ? { fill: FX.redBg, color: FX.redFg } : { fill: FX.bluBg, color: FX.bluFg });
  T(row, 64, 12, r[2], { size: 14.5, weight: 700, color: W.fg, font: MONO }); T(row, 64 + tw(r[2], 14.5, 700) + 14, 13, r[0], { size: 13.5, color: W.muted });
  T(row, 64, 36, (r[4] === "red" ? "Red Cell" : "Raven") + " · " + (r[5] === "—" ? "not assigned" : r[5]), { size: 13, color: r[5] === "—" ? W.warn : W.muted }); IC(row, "chevRight", 352, 22, 18, W.muted); hr(row, 64, 63, 326); });
mUrl(b, PLAN_URL + "/e/kestrel-ridge/roster");
return b.name;
