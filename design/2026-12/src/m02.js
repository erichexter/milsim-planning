// @page 02 · Family site + account
// M02 Family landing on a phone.
const b = board("M02 · Family landing — mobile 390", 1540, 0, 390, 1500);
let y = mHeader(b, { signedOut: true, product: "" });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
T(c, 20, 32, "BLUFOR", { size: 13, weight: 800, color: LIME, ls: 2 });
T(c, 20, 56, "Run your side like a unit.", { size: 34, weight: 800, color: W.fg, w: 350, lh: 1.15 });
T(c, 20, 146, "Recruit, organize and brief your faction on the web. Your players use BLUFOR Tracking, also without signal.", { size: 16, color: W.muted, w: 350, lh: 1.5 });
wBtn(c, 20, 240, "Plan my side, free", { w: 350, h: 48, size: 16 }); wBtn(c, 20, 298, "Get BLUFOR Tracking", { kind: "ghost", w: 350, h: 48, size: 16 });
link(c, 20, 1224, "Running the whole event? For small fields →", { size: 14 });
[["BLUFOR Planning", "Web · before the event", "Plan your side: recruiting, units, OPORD, map, radio.", "map", "#18213A", "#7FA6FF"], ["BLUFOR Tracking", "Phone · on game day", "Live map of your side, squads, orders. Works offline.", "locate", "#1A2614", LIME]].forEach(([n, s, d, ic, bg, col], i) => {
  const k = card(c, 20, 380 + i * 190, 350, 174, { name: "product: " + n }); iconTile(k, 20, 20, ic, col, bg, 44); T(k, 78, 22, n, { size: 18, weight: 800, color: W.fg }); T(k, 78, 48, s, { size: 13, color: W.muted });
  T(k, 20, 84, d, { size: 14.5, color: W.fg, w: 310, lh: 1.5 }); link(k, 20, 140, "See more →", { size: 14 }); });
T(c, 20, 780, "How it fits together", { size: 22, weight: 800, color: W.fg });
[["1", "Plan", "Recruit, units, briefing, map."], ["2", "Send", "Your side's game in Tracking."], ["3", "Play", "Download the map, join, play."]].forEach(([n, t, d], i) => { const ry = 826 + i * 72;
  const nb = G(c, "num " + n, 20, ry, 36, 36, i === 1 ? "#1A2614" : W.panel, { r: 18 }); TC(nb, 0, 0, 36, n, { size: 15, weight: 800, color: i === 1 ? LIME : W.fg, w: 36, align: "center" });
  T(c, 72, ry, t, { size: 16, weight: 700, color: W.fg }); T(c, 72, ry + 22, d, { size: 14, color: W.muted }); });
const pr = card(c, 20, 1060, 350, 150, { name: "pricing" }); T(pr, 20, 20, "Free during beta", { size: 20, weight: 800, color: W.fg }); T(pr, 20, 54, "BLUFOR Planning is in beta.", { size: 14, color: W.muted, w: 310 }); link(pr, 20, 104, "Start planning →", { size: 15 });
mUrl(b, "blufor.hexception.com");
return b.name;
