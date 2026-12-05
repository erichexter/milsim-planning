// @page 10 · Later: promoter listing (optional)
// PR1 List an event (promoter, OPTIONAL). A promoter who wants faction leaders to plan against one source of truth lists
// the event: name, dates, field, AO + base map, rules, factions with caps. Tickets stay on the promoter's own site.
// Nothing here is needed for path A: a faction leader can type an outside event in (C01).
const b = board("PR1 · Later (optional): a promoter lists a big event — desktop 1440", 0, 0, 1440, 1180);
pHeader(b, { user: ["KR", "Kestrel Ranch Events"] });
const c = G(b, "content", 0, 56, 1440, 1124, W.bg);
const X = 200, Wd = 1040;
chip(c, X, 28, "Later · optional · not needed for Plan my side", "muted");
T(c, X, 58, "List OP: KESTREL RIDGE", { size: 26, weight: 700, color: W.fg });
T(c, X, 96, "Faction leaders plan against your listing. You see head counts only; their rosters, briefings and maps stay with each side.", { size: 14.5, color: W.muted, w: Wd });
tabsRow(c, X, 136, ["Listing", "Faction leaders", "Head count"], "Listing", { w: Wd });
const L = card(c, X, 192, 600, 560, { name: "event facts" });
T(L, 24, 20, "Event", { size: 16, weight: 700, color: W.fg });
wInput(L, 24, 54, "Name", { w: 552, value: "OP: KESTREL RIDGE", req: true });
wInput(L, 24, 128, "Gate opens", { w: 176, value: "Sat Dec 12 · 06:30", suffix: "calendar" }); wInput(L, 212, 128, "Game starts", { w: 176, value: "Sat Dec 12 · 09:00", suffix: "calendar" }); wInput(L, 400, 128, "Game ends", { w: 176, value: "Sun Dec 13 · 13:00", suffix: "calendar" });
wInput(L, 24, 202, "Time zone", { w: 264, value: "Central (America/Chicago)", suffix: "chevDown" }); wInput(L, 300, 202, "Field", { w: 276, value: "Kestrel Ranch, Dripping Springs", suffix: "search" });
wInput(L, 24, 276, "Where players buy tickets", { w: 552, value: "kestrelranch.example/tickets", hint: "Shown on every faction's join page. BLUFOR does not sell tickets." });
T(L, 24, 372, "Field rules", { size: 14, weight: 700, color: W.fg });
const fr = G(L, "rules file", 24, 400, 552, 64, W.ink, { r: 8, stroke: W.line }); IC(fr, "file", 16, 22, 20, W.muted); T(fr, 48, 12, "kestrel-field-rules.pdf · 2 pages", { size: 14, weight: 600, color: W.fg }); T(fr, 48, 34, "Shown read-only in every faction's briefing", { size: 12.5, color: W.muted }); rlink(fr, 536, 22, "Replace");
T(L, 24, 500, "FPS limits, MED distances, the waiver and the marshal net (MURS 1) go here.", { size: 12.5, color: W.muted, w: 552 });
const M = card(c, X + 616, 192, 424, 316, { name: "AO and base map" });
T(M, 20, 18, "AO and base map", { size: 16, weight: 700, color: W.fg });
const mp = G(M, "map preview", 20, 52, 384, 190, null, { r: 8 }); aerial(mp, 0, 0, 384, 190, 21); aoOverlay(mp, 0, 0, 384, 190, { cell: 64 });
T(M, 20, 256, "2.4 km² · Kestrel drone survey · tile test passed", { size: 13, color: W.muted, w: 384 }); rlink(M, 404, 282, "Edit in map editor");
const Fc = card(c, X + 616, 524, 424, 228, { name: "factions" });
T(Fc, 20, 18, "Factions", { size: 16, weight: 700, color: W.fg });
[["Task Force Raven · BLUFOR", "cap 200", FX.blu], ["OPFOR", "cap 200", FX.red]].forEach(([n, cap, col], i) => { const ry = 56 + i * 50; R(Fc, 20, ry, 5, 32, col, { r: 2.5 }); T(Fc, 36, ry + 6, n, { size: 14.5, weight: 600, color: W.fg }); T(Fc, 404 - 80, ry + 6, cap, { size: 13.5, color: W.muted, w: 80, align: "right", font: MONO }); });
link(Fc, 20, 160, "+ Add a faction", { size: 14 });
T(Fc, 20, 190, "Each faction's leader sets their own, lower cap.", { size: 12.5, color: W.muted, w: 384 });
note(c, X, 772, Wd, "Changing dates, the AO or the rules after faction leaders started emails them. Their plans show the change and must check the map again before sending to Tracking.", "warn");
actionBar(b, 1180 - 72, "Cancel", [["Save draft", "ghost"], ["Publish listing", "primary"]], { x: X });
return b.name;
