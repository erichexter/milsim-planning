// @page 03 · Home + start a plan
// C06 Copy from a past plan (REQUIREMENTS §4 "Duplicate events from previous templates"): a faction leader reuses
// their own side's units, SOP and radio nets for the next event. Players never copy.
const b = board("C06 · Copy from a past Raven plan (dialog) — desktop 1440", 6650, 1100, 1440, 900);
pHeader(b);
const c = G(b, "content (behind dialog)", 0, 56, 1440, 844, W.bg);
T(c, 160, 36, "My plans", { size: 28, weight: 700, color: W.fg });
const m = wModal(b, 640, 740, "Copy from a past plan");
T(m, 24, 58, "Start Raven's plan for OP: KESTREL RIDGE from a plan you led before.", { size: 14, color: W.muted });
wLabel(m, 24, 94, "Copy from"); wSelect(m, 24, 114, 592, "Raven · OP: IRON RIDGE · Oct 17–18, 2026 · 151 players");
T(m, 24, 170, "Name, dates and field come from step 1. The AO is copied only for the same field.", { size: 13.5, color: W.muted, w: 592 });
T(m, 24, 244, "What to copy", { size: 14, weight: 700, color: W.fg });
const items = [["Platoons and squads (empty)", "5 platoons, 14 squads, names only", true], ["Unit leaders", "Asked again; nobody is placed without saying yes", false], ["Briefing: SOP, comms, what to bring", "3 sections; Situation and OPORD start empty", true], ["Radio nets", "8 nets; checked for conflicts again", true], ["Raven's own map points", "Only those inside the new AO", false], ["Questions on the join form", "4 questions", true], ["Map from a Tracking game you own", "Raven 2025 in Tracking: AO, base layer, points", false]];
items.forEach(([t, s, on], i) => { const iy = 272 + i * 44; wCheck(m, 24, iy, on, t, { w: 280 }); T(m, 304, iy + 1, s, { size: 13, color: W.muted, w: 312 }); });
note(m, 24, 590, 592, "Players and change requests are not copied. Recruiting can email last time's Raven players the new link.", "info");
wBtn(m, 640 - 24 - 190, 740 - 62, "Copy into Raven's plan", { w: 190 }); wBtn(m, 640 - 24 - 190 - 12 - 100, 740 - 62, "Cancel", { kind: "ghost", w: 100 });
return b.name;
