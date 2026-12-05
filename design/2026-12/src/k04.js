// @page 09 · Path B: small-field annual event
// K04 Path B gate on game morning, on a staff phone: check in signed-up players and add walk-ups; a walk-up is put on
// the smaller side and gets the side's Tracking join code. Needs signal; an offline gate record is Tracking work (T4).
const b = board("K04 · Path B: small-field annual event — gate check-in and walk-ups — mobile 390", 3080, 0, 390, 900);
let y = mHeader(b, { back: true, title: "Gate", sub: "Winter Op 2027 · Sat Jan 16", user: ["DM"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
[["In", "81", W.ok], ["Signed up", "96", W.fg], ["Walk-ups", "7", LINK]].forEach(([l, v, col], i) => { const k = card(c, 16 + i * 122, 12, 114, 70, { name: "stat: " + l }); kicker(k, 12, 10, l, { size: 10.5 }); T(k, 12, 30, v, { size: 24, weight: 800, color: col }); });
search(c, 16, 96, 358, "Name or callsign");
const rows = [["Ana Diaz", "ROOK", "Blue · Charlie", false], ["Ben Ortiz", "FLINT", "Red · Alpha", true], ["Cam Lee", "TANK", "Red · Delta", false]];
rows.forEach(([n, cs, sd, inn], i) => { const r = G(c, "player: " + cs, 16, 146 + i * 64, 358, 56, W.panel, { r: 10, stroke: W.line });
  T(r, 14, 9, cs + " · " + n, { size: 14.5, weight: 600, color: W.fg }); T(r, 14, 31, sd, { size: 12.5, color: W.muted });
  if (inn) chip(r, 358 - 14 - 70, 17, "In", "ok", { w: 70 }); else wBtn(r, 358 - 14 - 100, 10, "Check in", { w: 100, h: 36, sm: true }); });
const w = card(c, 16, 350, 358, 236, { name: "walk-up" });
T(w, 16, 14, "Walk-up", { size: 16, weight: 700, color: W.fg });
wInput(w, 16, 44, "Name", { w: 158, value: "Eli Moss" }); wInput(w, 184, 44, "Callsign", { w: 158, value: "FROST", mono: true });
T(w, 16, 124, "Goes to Red (47 vs 49) · squad Echo", { size: 13.5, color: W.fg }); rlink(w, 342, 124, "Change");
wBtn(w, 16, 164, "Add and show Red's QR", { w: 326, h: 42, icon: "qr" });
newWork(c, 16, 600, "OFFLINE GATE RECORD: NEW TRACKING WORK (T4)");
mUrl(b, PLAN_URL + "/e/cedar-hill-winter-op-2027/gate");
return b.name;
