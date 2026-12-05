// @page 03 · Organizer home + create event
// C06 Duplicate a past event (REQUIREMENTS §4 "Duplicate events from previous templates"): pick what to copy; players never copy.
const b = board("C06 · Duplicate a past event (dialog) — desktop 1440", 6650, 1100, 1440, 900);
pHeader(b);
const c = G(b, "content (behind dialog)", 0, 56, 1440, 844, W.bg);
T(c, 160, 36, "Events", { size: 28, weight: 700, color: W.fg });
const m = wModal(b, 640, 610, "Duplicate a past event");
T(m, 24, 58, "Start a new draft from an event you ran before.", { size: 14, color: W.muted });
wLabel(m, 24, 94, "Copy from"); wSelect(m, 24, 114, 592, "OP: IRON RIDGE · Oct 17–18, 2026 · 288 players");
T(m, 24, 168, "What to copy", { size: 14, weight: 700, color: W.fg });
const items = [["Sides and factions", "2 factions, colors, caps", true], ["Platoons and squads (empty)", "5 platoons, 18 squads, names only", true], ["Briefing sections", "6 sections; dates in the text are not changed, check them", true], ["Map resources", "AO boundary, base layer, 4 files", true], ["Radio plan", "14 channels", true], ["Sign-up questions", "5 questions", true]];
items.forEach(([t, s, on], i) => { const iy = 196 + i * 44; wCheck(m, 24, iy, on, t, { w: 280 }); T(m, 304, iy + 1, s, { size: 13, color: W.muted, w: 312 }); });
note(m, 24, 470, 592, "Players, leaders and change requests are not copied. Old players can sign up again through the new link.", "info");
wBtn(m, 640 - 24 - 190, 610 - 62, "Create draft copy", { w: 190 }); wBtn(m, 640 - 24 - 190 - 12 - 100, 610 - 62, "Cancel", { kind: "ghost", w: 100 });
return b.name;
