// @page 03 · Home + start a plan
// C02 Plan my side 2 of 3: your side. Name, color, cap; staff optional (add later). OPFOR is just a name,
// optionally with color and size. Growth loop: a soft, unticked invite for the OPFOR leader; never blocks.
const b = board("C02 · Plan my side 2 of 3: your side — desktop 1440", 1540, 1100, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · OP: KESTREL RIDGE (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Your side (BLUFOR)", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 2, { w: 880 });
const k = card(c, X, 152, 880, 250, { name: "your side" });
R(k, 0, 0, 6, 250, FX.blu, { r: 0 });
wInput(k, 28, 24, "Side name", { w: 300, value: "Task Force Raven", req: true }); wInput(k, 344, 24, "Short name", { w: 160, value: "Raven" });
wLabel(k, 520, 24, "Color"); const sw = G(k, "color", 520, 44, 64, 36, W.panel, { r: 8, stroke: CTRL }); R(sw, 10, 9, 18, 18, FX.blu, { r: 4 }); IC(sw, "chevDown", 38, 9, 18, W.muted);
wInput(k, 600, 24, "Cap", { w: 120, value: "200", mono: true, hint: "Optional" });
wInput(k, 28, 118, "Co-leaders (optional), by email", { w: 560, placeholder: "jo.park@example.com", hint: "Add now or later in Faction settings. You can run Raven alone." });
const o = card(c, X, 418, 880, 230, { name: "OPFOR (optional)" });
T(o, 24, 20, "OPFOR", { size: 16, weight: 700, color: W.fg }); chip(o, 24 + tw("OPFOR", 16, 700) + 12, 22, "Optional", "muted");
T(o, 24, 46, "The side you play against. Just a name for your briefing and map; OPFOR never sees your plan.", { size: 13.5, color: W.muted, w: 820 });
wInput(o, 24, 78, "Name", { w: 300, value: "OPFOR" });
wLabel(o, 340, 78, "Color"); const sw2 = G(o, "color", 340, 98, 64, 36, W.panel, { r: 8, stroke: CTRL }); R(sw2, 10, 9, 18, 18, FX.red, { r: 4 }); IC(sw2, "chevDown", 38, 9, 18, W.muted);
wInput(o, 420, 78, "About how many", { w: 160, value: "200", mono: true, hint: "For your briefing only" });
wCheck(o, 24, 168, false, "Invite the OPFOR leader to plan with BLUFOR too (plans stay private)", { w: 560 });
T(o, 600, 170, "Ticking shows an email field.", { size: 12.5, color: W.muted, w: 256 });
actionBar(b, 900 - 72, "Back", [["Next: your people", "primary"]], { x: X });
return b.name;
