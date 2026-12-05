// @page 07 · Send to Tracking (handoff)
// G04 Sending stopped partway (B3): the games exist, one part failed; players have NOT been told yet. Retry only the
// failed part; emails go out when everything is in. No base-layer 403 here: Tracking never fetches tiles, so Planning
// tests the tile URL before sending (G01, MP2).
const b = board("G04 · Sending Raven: one part failed — desktop 1440", 6160, 0, 1440, 900);
pHeader(b);
const c = pSide(b, "Go live", { status: "Sending stopped", statusKind: "err" });
pTitle(c, "Send Raven to BLUFOR Tracking", null);
const k = card(c, 40, 100, 760, 640, { name: "result", stroke: "#5A4520" });
iconTile(k, 24, 24, "warn", W.warn, "#2B2414", 48);
T(k, 88, 26, "1 part did not arrive. Players have not been told yet.", { size: 20, weight: 700, color: W.fg, w: 640 });
T(k, 88, 58, "Retry the failed part. The invites and the first order go out when every part is in; no game is created twice.", { size: 14, color: W.muted, w: 640, lh: 1.5 });
const parts = [["Game and co-leaders", "ok", "OP: KESTREL RIDGE · Raven; you and ATLAS added"], ["Units and roster", "ok", "5 platoons, 14 squads · 164 players"], ["AO boundary, grid, base layer", "ok", "From your map, set in Raven's game"],
  ["Points and zones", "err", "Timed out after 7 of 11. Before retrying we read Raven's points back from Tracking and match by name, so none is added twice."], ["Event briefing", "ok", "6 sections, 2 files"], ["First order and our email", "wait", "Waiting: sent after the parts above"]];
parts.forEach(([t, st, s], i) => { const ry = 118 + i * 64; const col = st === "ok" ? W.ok : st === "err" ? W.err : W.muted;
  if (st === "wait") E(k, 26, ry + 3, 14, 14, null, { stroke: CTRL, sw: 1.5 }); else IC(k, st === "ok" ? "check" : "x", 24, ry + 2, 18, col, 2.6);
  T(k, 56, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 220 }); T(k, 290, ry, s, { size: 13.5, color: st === "err" ? W.err : W.muted, w: 446, lh: 1.4 });
  if (i < parts.length - 1) hr(k, 56, ry + 50, 680); });
newWork(k, 290, 118 + 4 * 64 + 24);
wBtn(k, 24, 560, "Retry the failed part", { w: 230, icon: "refresh" });
T(k, 270, 570, "Players have not seen anything yet, so they do not need to download again.", { size: 13, color: W.muted, w: 470 });
T(c, 820, 100, "Sending log", { size: 15, weight: 700, color: W.fg });
T(c, 820, 128, "18:00:02  Raven game created\n18:00:03  co-leaders added\n18:00:04  units, 164 members\n18:00:05  boundary, grid, basemap\n18:00:09  points 7/11\n18:00:39  points  timeout\n18:00:40  stopped before invites", { size: 12.5, color: W.muted, font: MONO, w: 330, lh: 1.7 });
return b.name;
