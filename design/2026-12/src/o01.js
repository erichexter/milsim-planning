// @page 03 · Organizer home + create event
// O01 My events: events I organize (with readiness) and events I play in; one account for both roles.
const b = board("O01 · My events — desktop 1440", 0, 0, 1440, 1000);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 160, Wd = 1120;
T(c, X, 36, "Events", { size: 28, weight: 700, color: W.fg });
wBtn(c, X + Wd - 150, 34, "New event", { w: 150, icon: "plus" });
wBtn(c, X + Wd - 150 - 12 - 210, 34, "Duplicate past event", { kind: "ghost", w: 210, icon: "copy" });
tabsRow(c, X, 96, [["Upcoming", "5"], ["Past", "11"]], "Upcoming", { w: Wd });
kicker(c, X, 160, "I organize · 3");
const evs = [
  ["OP: KESTREL RIDGE", "Sat Dec 12 – Sun Dec 13, 2026 · Kestrel Ranch, Dripping Springs, TX", ["Published", "open"], "312 / 400 registered", 0.875, "Ready · 2 recommendations", "Organizer"],
  ["OP: COLD STEEL", "Sat Jan 23, 2027 · Hill Country Airsoft, Marble Falls, TX", ["Draft", "draft"], "0 registered · sign-up not open", 0.25, "2 of 8 ready", "Organizer"],
  ["Saturday skirmish (Dec 5)", "Today · Kestrel Ranch · 09:00 – 16:00", ["Live in Tracking", "live"], "64 players · 58 joined in Tracking", 1, "Live since 08:12", "Co-organizer"],
];
evs.forEach(([n, d, st, reg, f, ready, role], i) => { const k = card(c, X, 186 + i * 132, Wd, 120, { name: "event: " + n });
  const live = st[1] === "live";
  const dt = G(k, "date block", 20, 20, 64, 80, W.ink, { r: 10 });
  T(dt, 0, 12, ["DEC", "JAN", "DEC"][i], { size: 12, weight: 700, color: live ? W.ok : W.muted, w: 64, align: "center", ls: 0.6 }); T(dt, 0, 32, ["12", "23", "5"][i], { size: 28, weight: 800, color: W.fg, w: 64, align: "center" });
  T(k, 104, 20, n, { size: 18, weight: 700, color: W.fg }); chip(k, 104 + tw(n, 18, 700) + 14, 22, st[0], st[1], { dot: true });
  T(k, 104, 50, d, { size: 13.5, color: W.muted }); T(k, 104, 78, reg + "  ·  you are " + role, { size: 13.5, color: W.fg });
  const rx = Wd - 430; kicker(k, rx, 24, live ? "In BLUFOR Tracking" : "Ready to go live", { size: 11 }); bar(k, rx, 48, 200, f, { color: live ? W.ok : f < 0.5 ? W.warn : W.accent }); T(k, rx, 64, ready, { size: 13, color: W.muted });
  if (live) wBtn(k, Wd - 190, 40, "Open in Tracking", { kind: "ghost", w: 170, icon: "ext" }); else wBtn(k, Wd - 110, 40, "Open", { kind: "ghost", w: 90 }); });
kicker(c, X, 600, "I play in · 2");
const pl = [["OP: NIGHTFALL", "Sat Dec 19 · Lone Star Tactical (organizer: R. Shaw)", "1st Plt · 1-2 · Squad leader", ["Published", "open"]], ["Hill Country 24h", "Feb 6–7, 2027 · Marble Falls", "Registered · not assigned yet", ["Published", "open"]]];
pl.forEach(([n, d, a, st], i) => { const r = card(c, X, 626 + i * 76, Wd, 64, { name: "playing: " + n }); IC(r, "flag", 20, 22, 20, W.muted);
  T(r, 56, 12, n, { size: 15, weight: 700, color: W.fg }); T(r, 56, 34, d, { size: 13, color: W.muted }); T(r, Wd - 340, 22, a, { size: 13.5, color: a.includes("not") ? W.warn : W.fg, w: 280 }); IC(r, "chevRight", Wd - 38, 22, 20, W.muted); });
return b.name;
