// @page 07 · Send to Tracking (handoff)
// G11 PROPOSED Tracking iOS: the Event briefing — a read-only document per game, cached for offline, with files.
// Separate from orders (orders cannot be pinned or edited and are plain text up to 1000 characters,
// services/FieldCoord.Api/GameplanEndpoints.cs, FieldCoordDb.cs:163). All of this is NEW TRACKING WORK (B1, M15).
const b = board("G11 · Tracking iOS: Event briefing, offline (proposed) — iPhone 17 Pro", 5620, 1300, 402, 874, I.bg);
iStatus(b);
const g = G(b, "nav", 0, 54, 402, 44, null); IC(g, "chevLeft", 14, 10, 24, I.blue, 2.6); TC(g, 38, 0, 44, "Game", { size: 17, color: I.blue });
T(b, 20, 104, "Event briefing", { size: 30, weight: 800, color: I.fg });
T(b, 20, 144, "OP: KESTREL RIDGE · Raven", { size: 15, color: I.sec });
const off = G(b, "offline state", 20, 176, 362, 44, "#14361F", { r: 12 }); IC(off, "check", 12, 12, 20, I.green, 2.6); TC(off, 42, 0, 44, "Saved for offline · version 5, Dec 11 18:01", { size: 14, weight: 600, color: I.green });
iList(b, 20, 236, 362, [
  { title: "Situation", chevron: true }, { title: "Schedule", sub: "Changed Dec 11", subColor: "#6FB1FF", chevron: true }, { title: "Raven: mission", chevron: true },
  { title: "Raven: comms plan", sub: "Your nets: FRS 8, FRS 1", chevron: true }, { title: "Rules and safety", chevron: true },
], { header: "Sections", rh: 56 });
iList(b, 20, 560, 362, [{ title: "Kestrel field map (print).pdf", sub: "4.2 MB · saved", icon: "file", chevron: true }, { title: "Scoring-sheet.pdf", sub: "220 KB · saved", icon: "file", chevron: true }], { header: "Files", rh: 60 });
newWork(b, 20, 730, "PROPOSED: NEW TRACKING WORK");
T(b, 20, 760, "Read-only. Comes from BLUFOR Planning. Not an order: nothing to acknowledge.", { size: 13, color: I.sec, w: 362, lh: 1.4 });
iHome(b);
return b.name;
