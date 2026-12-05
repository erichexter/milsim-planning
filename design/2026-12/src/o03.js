// @page 03 · Home + start a plan
// O03 My events on a phone.
const b = board("O03 · My plans — mobile 390", 3080, 0, 390, 844);
let y = mHeader(b);
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
T(c, 16, 18, "My plans", { size: 24, weight: 800, color: W.fg });
const nb = G(c, "new event", 390 - 16 - 44, 14, 44, 44, W.accent, { r: 22 }); IC(nb, "plus", 11, 11, 22, "#FFFFFF");
const segs = G(c, "segmented", 16, 72, 358, 36, W.ink, { r: 10, stroke: W.line });
[["Upcoming", true], ["Past", false]].forEach(([t, on], i) => { const s = G(segs, "seg: " + t, 2 + i * 177, 2, 177, 32, on ? RAISED : null, { r: 8 }); TC(s, 0, 0, 32, t, { size: 13.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted, w: 177, align: "center" }); });
kicker(c, 16, 122, "Sides I lead · 2");
const evs = [["Task Force Raven", "BLUFOR · OP: KESTREL RIDGE · Dec 12–13", ["Recruiting", "open"], "164/200 · ready, 2 to look at", 0.85], ["Task Force Raven", "BLUFOR · Hill Country 24h · Feb 6", ["New plan", "draft"], "1 of 7 ready", 0.2]];
evs.forEach(([n, d, st, s, f], i) => { const k = card(c, 16, 146 + i * 138, 358, 126, { name: "event: " + n });
  T(k, 16, 14, n, { size: 16, weight: 700, color: W.fg, w: 230 }); chip(k, 358 - 16 - Math.round(tw(st[0].toUpperCase(), 11, 700) + 32), 14, st[0], st[1], { dot: true });
  T(k, 16, 40, d, { size: 13, color: W.muted }); bar(k, 16, 74, 326, f, { color: st[1] === "live" ? W.ok : f < 0.5 ? W.warn : W.accent }); T(k, 16, 92, s, { size: 13, color: W.fg }); });
mUrl(b, PLAN_URL);
kicker(c, 16, 436, "Sides I help plan · 1");
const hp = card(c, 16, 460, 358, 78, { name: "helping: Task Force Saber" });
R(hp, 16, 16, 4, 44, FX.blu, { r: 2 }); T(hp, 30, 14, "Task Force Saber · BLUFOR", { size: 16, weight: 700, color: W.fg }); T(hp, 30, 40, "Lone Star Winter Op · Jan 23 · co-leader", { size: 13, color: W.muted, w: 310 });
return b.name;
