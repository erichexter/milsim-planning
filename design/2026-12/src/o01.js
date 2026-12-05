// @page 03 · Home + start a plan
// O01 My plans (BARON): the sides I lead, then events I play in. One account. Path B (a small field's annual event)
// is only a quiet link at the bottom.
const b = board("O01 · My plans — desktop 1440", 0, 0, 1440, 900);
pHeader(b, { nav: "My plans" });
const c = G(b, "content", 0, 56, 1440, 1004, W.bg);
const X = 160, Wd = 1120;
T(c, X, 36, "My plans", { size: 28, weight: 700, color: W.fg });
wBtn(c, X + Wd - 250, 34, "Plan my side for an event", { w: 250, icon: "plus" });
tabsRow(c, X, 96, [["Upcoming", "4"], ["Past", "9"]], "Upcoming", { w: Wd });
kicker(c, X, 160, "Sides I lead · 2");
const sides = [
  ["Task Force Raven", "BLUFOR · OP: KESTREL RIDGE · Sat Dec 12 – Sun Dec 13 · Kestrel Ranch", ["Recruiting", "open"], "164 / 200 on Raven · you are Faction leader", 0.85, "Ready · 2 to look at", FX.blu, "DEC", "12"],
  ["Task Force Raven", "BLUFOR · Hill Country 24h · Feb 6–7, 2027 · Marble Falls", ["New plan", "draft"], "0 on Raven · link not open yet", 0.2, "1 of 7 ready", FX.blu, "FEB", "6"],
];
sides.forEach(([n, d, st, reg, f, ready, col, mo, dd], i) => { const k = card(c, X, 186 + i * 132, Wd, 120, { name: "side: " + d.split(" ·")[0] });
  const dt = G(k, "date block", 20, 20, 64, 80, W.ink, { r: 10 });
  T(dt, 0, 12, mo, { size: 12, weight: 700, color: W.muted, w: 64, align: "center", ls: 0.6 }); T(dt, 0, 32, dd, { size: 28, weight: 800, color: W.fg, w: 64, align: "center" });
  R(k, 104, 22, 5, 22, col, { r: 2.5 }); T(k, 118, 20, n, { size: 18, weight: 700, color: W.fg }); chip(k, 118 + tw(n, 18, 700) + 12, 22, st[0], st[1], { dot: true });
  T(k, 104, 50, d, { size: 13.5, color: W.muted, w: 560 }); T(k, 104, 78, reg, { size: 13.5, color: W.fg });
  const rx = Wd - 430; kicker(k, rx, 24, "Ready to send", { size: 11 }); bar(k, rx, 48, 200, f, { color: f < 0.5 ? W.warn : W.accent }); T(k, rx, 64, ready, { size: 13, color: W.muted });
  wBtn(k, Wd - 110, 40, "Open", { kind: "ghost", w: 90 }); });
kicker(c, X, 466, "Sides I help plan · 1");
const hp = card(c, X, 492, Wd, 72, { name: "helping: Task Force Saber" });
R(hp, 20, 22, 5, 28, FX.blu, { r: 2.5 }); T(hp, 36, 14, "Task Force Saber · BLUFOR · Lone Star Winter Op", { size: 15, weight: 700, color: W.fg }); T(hp, 36, 38, "Sat Jan 23, 2027 · Bastrop · led by KITE", { size: 13, color: W.muted });
chip(hp, Wd - 340, 24, "Co-leader", "blu"); wBtn(hp, Wd - 110, 16, "Open", { kind: "ghost", w: 90 });
kicker(c, X, 590, "I play in · 1");
const r = card(c, X, 616, Wd, 64, { name: "playing: OP: NIGHTFALL" }); IC(r, "flag", 20, 22, 20, W.muted);
T(r, 56, 12, "OP: NIGHTFALL · OPFOR", { size: 15, weight: 700, color: W.fg }); T(r, 56, 34, "Sat Dec 19 · Lone Star Tactical", { size: 13, color: W.muted }); T(r, Wd - 340, 22, "1st Plt · 1-2 · Squad leader", { size: 13.5, color: W.fg, w: 280 }); IC(r, "chevRight", Wd - 38, 22, 20, W.muted);
T(c, X, 716, "Running the whole event at your field?", { size: 13.5, color: W.muted }); link(c, X + 252, 716, "Run your field's annual event →", { size: 13.5 });
return b.name;
