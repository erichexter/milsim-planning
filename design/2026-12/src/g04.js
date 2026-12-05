// @page 07 · Go live (handoff to Tracking)
// G04 Go live failed partway: the game exists, two parts failed; retry only those, never duplicate the game.
const b = board("G04 · Go live: some parts failed — desktop 1440", 4620, 0, 1440, 900);
pHeader(b);
const c = pSide(b, "Go live", { status: "Live in Tracking", statusKind: "live" });
pTitle(c, "Go live in BLUFOR Tracking", null);
const k = card(c, 40, 100, 760, 620, { name: "result", stroke: "#5A4520" });
iconTile(k, 24, 24, "warn", W.warn, "#2B2414", 48);
T(k, 88, 26, "The games are live, but 2 parts did not arrive", { size: 20, weight: 700, color: W.fg, w: 640 });
T(k, 88, 58, "Players can join and see the roster and orders. Fix the 2 parts and retry; no game is created twice.", { size: 14, color: W.muted, w: 640, lh: 1.5 });
const parts = [["Games and units", "ok", "2 games (Raven, Red Cell), 5 platoons, 18 squads"], ["Roster (312 players)", "ok", "312 added"], ["AO boundary and grid", "ok", "Set"], ["Orders (5)", "ok", "Pinned, with the map download reminder first"], ["Base layer", "err", "Tracking could not load the tile URL (HTTP 403). Check the URL and the key in Maps."], ["Points of interest", "err", "Timed out after 7 of 12. Retry sends the other 5."], ["Join link + email", "ok", "Sent to 312"]];
parts.forEach(([t, st, s], i) => { const ry = 118 + i * 60; const col = st === "ok" ? W.ok : W.err;
  IC(k, st === "ok" ? "check" : "x", 24, ry + 2, 18, col, 2.6); T(k, 56, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 220 }); T(k, 290, ry, s, { size: 13.5, color: st === "ok" ? W.muted : W.err, w: 446, lh: 1.4 });
  if (i < parts.length - 1) hr(k, 56, ry + 48, 680); });
wBtn(k, 24, 554, "Retry the 2 failed parts", { w: 240, icon: "refresh" }); wBtn(k, 276, 554, "Fix base layer in Maps", { kind: "ghost", w: 220 });
T(c, 820, 100, "Retry log", { size: 15, weight: 700, color: W.fg });
T(c, 820, 128, "18:00:02  2 games created\n18:00:04  312 members added\n18:00:05  boundary set\n18:00:09  basemap  403 Forbidden\n18:00:39  pois 7/12  timeout", { size: 12.5, color: W.muted, font: MONO, w: 330, lh: 1.7 });
return b.name;
