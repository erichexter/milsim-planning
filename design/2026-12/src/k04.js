// @page 09 · Path B: small-field annual event
// K04 Path B gate, in BLUFOR Tracking on Dee's phone (review 2 M14). Choice: the gate lives in Tracking, not in
// Planning. Planning is online only; the gate is where signal is worst, and Tracking already works offline. Players
// do not need the app: check-in is by name, and a walk-up is added to the roster (callsign, side, squad) on the spot.
// The app is optional for them (Hex default 5). Offline gate record + offline walk-up add = NEW TRACKING WORK (T4).
const b = board("K04 · Path B: small-field annual event — gate in Tracking, works offline — iPhone 17 Pro", 4620, 0, 402, 874, I.bg);
iStatus(b);
const g = G(b, "nav", 0, 54, 402, 44, null); IC(g, "chevLeft", 14, 10, 24, I.blue, 2.6); TC(g, 38, 0, 44, "Game", { size: 17, color: I.blue });
T(b, 20, 104, "Gate", { size: 30, weight: 800, color: I.fg });
T(b, 20, 144, "Winter Op 2027 · BLUFOR and OPFOR", { size: 15, color: I.sec });
const off = G(b, "offline state", 20, 174, 362, 40, "#3A2A10", { r: 12 }); IC(off, "wifiOff", 12, 10, 20, "#FFB340", 2.2); TC(off, 42, 0, 40, "No signal · 6 check-ins saved, sync later", { size: 14, weight: 600, color: "#FFB340" });
[["In", "81"], ["Signed up", "96"], ["Walk-ups", "7"]].forEach(([l, v], i) => { const k = G(b, "stat: " + l, 20 + i * 122, 226, 114, 64, I.g1, { r: 12 }); T(k, 12, 8, l, { size: 13, color: I.sec }); T(k, 12, 28, v, { size: 24, weight: 800, color: I.fg }); });
iField(b, 20, 302, 362, { placeholder: "Name or callsign", icon: "search", h: 44 });
iList(b, 20, 358, 362, [
  { title: "ROOK · Ana Diaz", sub: "BLUFOR · Charlie · no app, fine", trail: "Check in", trailColor: I.blue, trailWeight: 600 },
  { title: "FLINT · Ben Ortiz", sub: "OPFOR · Alpha", pill: "In" },
  { title: "TANK · Cam Lee", sub: "OPFOR · Delta", trail: "Check in", trailColor: I.blue, trailWeight: 600 },
], { rh: 60 });
iList(b, 20, 554, 362, [{ title: "Add a walk-up", sub: "To OPFOR (47 vs 49), squad Echo", icon: "userPlus", iconBg: "#16263F", iconColor: I.blue, chevron: true }], { rh: 64, footer: "Uses the app? Show OPFOR's code after adding them. No app? They play without the live map." });
newWork(b, 20, 708, "OFFLINE GATE + WALK-UP: NEW TRACKING WORK (T4)");
iHome(b);
return b.name;
