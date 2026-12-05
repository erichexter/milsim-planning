// @page 07 · Send to Tracking (handoff)
// G10 Marshal on game day (M1): the event staff is in both faction games, so a marshal switches with Tracking's existing
// game switcher (apps/ios/AirsoftField/Home/GameSwitcherViews.swift; Android SwitchGame.kt). Grouping the two games
// under one event header is NEW TRACKING WORK.
const b = board("G10 · Tracking iOS: marshal switches side games — iPhone 17 Pro", 5120, 1300, 402, 874, I.bg);
iMapScene(b, 0, 0, 402, 874, { seed: 44 });
iGamePill(b, 20, 62, "OP: KESTREL RIDGE · Raven", { w: 300 });
R(b, 0, 0, 402, 874, "#000000", { op: 0.45, name: "dim" });
iStatus(b);
const s = iSheet(b, 330, "Switch game", { right: "Done" });
T(s, 20, 76, "OP: KESTREL RIDGE", { size: 13, weight: 600, color: I.sec, upper: true, ls: 0.4 }); newWork(s, 230, 74, "EVENT GROUPING: NEW");
iList(s, 16, 100, 370, [
  { title: "Raven", sub: "Marshal · 132 on the map", icon: "flag", iconBg: "#0F2E2C", iconColor: "#5FD8CC", check: true },
  { title: "Red Cell", sub: "Marshal · 109 on the map", icon: "flag", iconBg: "#3A2312", iconColor: "#FFA266" },
], { rh: 66 });
T(s, 20, 252, "You are on both rosters as Marshal. Switching keeps both maps downloaded.", { size: 14, color: I.sec, w: 360, lh: 1.4 });
iList(s, 16, 300, 370, [{ title: "Saturday skirmish (Dec 5)", sub: "Ended", icon: "flag", chevron: true }], { header: "Other games", rh: 62 });
iHome(b);
return b.name;
