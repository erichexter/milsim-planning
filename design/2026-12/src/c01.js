// @page 03 · Home + start a plan
// C01 Plan my side 1 of 3: the event. Path A start, built for one faction leader alone: type the event's name, dates
// and field. Nothing is asked about a promoter or the other side, and nothing is shared with them. About two minutes.
const b = board("C01 · Plan my side 1 of 3: the event — desktop 1440", 0, 1100, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · takes about 2 minutes", { size: 13, color: W.muted }); T(c, X, 48, "Which event is your side playing?", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 1, { w: 880 });
wInput(c, X, 156, "Event name", { w: 560, value: "OP: KESTREL RIDGE", req: true, focus: true, hint: "As the event calls it. Your players see this name." });
wInput(c, X, 248, "Game starts", { w: 270, value: "Sat, Dec 12, 2026 · 09:00", suffix: "calendar", req: true });
wInput(c, X + 286, 248, "Ends", { w: 270, value: "Sun, Dec 13, 2026 · 13:00", suffix: "calendar" });
wInput(c, X + 572, 248, "Gate opens (optional)", { w: 270, value: "Sat · 06:30", suffix: "clock" });
T(c, X, 318, "Time zone: Central, from the field.", { size: 12.5, color: W.muted }); link(c, X + 214, 318, "Change", { size: 12.5 });
wInput(c, X, 340, "Field", { w: 560, value: "Kestrel Ranch, Dripping Springs, TX", suffix: "search", req: true, hint: "Centers your map. You draw the AO later, from the event's field map if it has one." });
const mp = G(c, "field preview", X + 582, 340, 260, 96, null, { r: 10, stroke: W.line });
aerial(mp, 0, 0, 260, 96, 11); E(mp, 120, 38, 20, 20, W.accent, { stroke: "#FFFFFF", sw: 3 });
wInput(c, X, 450, "Event website or ticket page", { w: 560, value: "kestrelranch.example/kestrel-ridge", hint: "Optional. Shown to your players so they buy tickets from the event." });
note(c, X, 548, 842, "Your plan is private to you and your co-leaders. The event and the other side do not need BLUFOR, and nothing is sent to them.", "info");
T(c, X, 620, "Planned a side before?", { size: 13.5, color: W.muted }); link(c, X + 158, 620, "Copy from a past plan", { size: 13.5 });
actionBar(b, 900 - 72, "Cancel", [["Next: your side", "primary"]], { x: X, note: "" });
return b.name;
