// @page 07 · Send to Tracking (handoff)
// G08 PROPOSED Tracking iOS change: game detail (1.0.3 H14) for a game from Planning, with the Event briefing row
// (NEW TRACKING WORK) and the planned-in-Planning card. Back label follows the 1.0.3 H14 design ("Games").
const b = board("G08 · Tracking iOS: game from Planning (proposed) — iPhone 17 Pro", 4620, 1300, 402, 874, I.bg);
iStatus(b);
const g = G(b, "nav", 0, 54, 402, 44, null); IC(g, "chevLeft", 14, 10, 24, I.blue, 2.6); TC(g, 38, 0, 44, "Games", { size: 17, color: I.blue });
stateChip(b, 20, 108, "SAT 9:00 AM", "up"); T(b, 140, 110, "Not started yet", { size: 15, color: I.sec });
T(b, 20, 140, "OP: KESTREL RIDGE", { size: 30, weight: 800, color: I.fg }); T(b, 20, 180, "Task Force Raven · Sat, Dec 12 · Kestrel Ranch", { size: 15, color: I.sec });
const mp = G(b, "map preview", 20, 212, 362, 118, null, { r: 16 }); aerial(mp, 0, 0, 362, 118, 44); aoOverlay(mp, 0, 0, 362, 118, { cell: 60 });
iBtn(b, 20, 342, 362, "Download map for the field", { icon: "download", h: 52 });
T(b, 20, 402, "About 13 MB · do it before you drive out", { size: 14, color: I.sec, w: 362 });
iList(b, 20, 440, 362, [
  { title: "1-1 Viper · Squad leader", sub: "1st Plt “Hammer” · Raven", icon: "shield", iconBg: "#0F2E2C", iconColor: "#5FD8CC", chevron: true },
  { title: "Event briefing", sub: "6 sections, 2 files · offline", icon: "book", chevron: true },
], { header: "Your unit", rh: 66 });
newWork(b, 20, 612);
const pl = G(b, "planned in Planning", 20, 650, 362, 100, "#1A2614", { r: 14 });
wedge(pl, 14, 16, 32); T(pl, 58, 14, "Planned in BLUFOR Planning", { size: 15, weight: 700, color: "#FFFFFF" });
T(pl, 58, 36, "Your squad, briefing and roster come from the event's planning site.", { size: 13.5, color: I.sec, w: 290, lh: 1.35 });
T(pl, 58, 74, "Open in Planning ↗", { size: 14, weight: 600, color: I.blue });
iHome(b);
return b.name;
