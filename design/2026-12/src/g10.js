// @page 07 · Send to Tracking (handoff)
// G10 Path B (small-field annual event, one organizer): the organizer owns both side games, so they switch with Tracking's existing
// game switcher (apps/ios/AirsoftField/Home/GameSwitcherViews.swift; Android SwitchGame.kt). Grouping the two games
// under one event header is NEW TRACKING WORK.
const b = board("G10 · Path B: small-field organizer switches side games (Tracking iOS) — iPhone 17 Pro", 5120, 1300, 402, 874, I.bg);
iMapScene(b, 0, 0, 402, 874, { seed: 44 });
iGamePill(b, 20, 62, "Winter Op 2027 · BLUFOR", { w: 300 });
R(b, 0, 0, 402, 874, "#000000", { op: 0.45, name: "dim" });
iStatus(b);
const s = iSheet(b, 330, "Switch game", { right: "Done" });
T(s, 20, 76, "Winter Op 2027", { size: 13, weight: 600, color: I.sec, upper: true, ls: 0.4 }); newWork(s, 230, 74, "EVENT GROUPING: NEW");
iList(s, 16, 100, 370, [
  { title: "BLUFOR", sub: "Owner · 52 on the map", icon: "flag", iconBg: "#0F2E2C", iconColor: "#5FD8CC", check: true },
  { title: "OPFOR", sub: "Owner · 51 on the map", icon: "flag", iconBg: "#3A2312", iconColor: "#FFA266" },
], { rh: 66 });
T(s, 20, 252, "You run both sides of the field's event. Switching keeps both maps downloaded.", { size: 14, color: I.sec, w: 360, lh: 1.4 });
iList(s, 16, 300, 370, [{ title: "Winter Op 2026 · BLUFOR", sub: "Ended · Jan 17, 2026", icon: "flag", chevron: true }], { header: "Other games", rh: 62 });
iHome(b);
return b.name;
