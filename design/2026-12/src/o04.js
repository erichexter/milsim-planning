// @page 03 · Home + start a plan
// O04 My events, loading: skeleton rows in the real layout (no spinner page). After 3 s a "still loading" line.
const b = board("O04 · My plans, loading — desktop 1440", 4570, 0, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 160, Wd = 1120;
T(c, X, 36, "My plans", { size: 28, weight: 700, color: W.fg });
wBtn(c, X + Wd - 250, 34, "Plan my side for an event", { w: 250, icon: "plus" });
tabsRow(c, X, 96, ["Upcoming", "Past"], "Upcoming", { w: Wd });
for (let i = 0; i < 3; i++) { const k = card(c, X, 160 + i * 132, Wd, 120, { name: "skeleton row" });
  skel(k, 20, 20, 64, 80, { r: 10 }); skel(k, 104, 24, 260, 18); skel(k, 104, 54, 420, 12); skel(k, 104, 80, 220, 12); skel(k, Wd - 330, 46, 200, 8, { r: 4 }); skel(k, Wd - 110, 40, 90, 38, { r: 8 }); }
T(c, X, 572, "Still loading… the server can take up to 20 seconds to wake up.", { size: 13.5, color: W.muted });
return b.name;
