// @page 04 · Event workspace
// H01 Factions & units builder: drag players from "Not assigned" (grouped by team) into squads; one faction at a time.
const b = board("H01 · Factions & units builder (drag and drop) — desktop 1440", 0, 2400, 1440, 1100);
pHeader(b);
const c = pSide(b, "Factions & units");
pTitle(c, "Factions & units", null);
T(c, 40, 72, "Drag players into squads, or select several and use Move to. Team-mates are kept together in the list.", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 150, 30, "Add platoon", { w: 150, icon: "plus" });
// faction switch
const fs = G(c, "faction tabs", 40, 116, 1112, 48, null);
[["Task Force Raven", "164 players · 5 platoons", FX.blu, true], ["Red Cell", "148 players · 4 platoons", FX.red, false]].forEach(([n, s, col, on], i) => {
  const g = G(fs, "faction: " + n, i * 290, 0, 278, 48, on ? W.panel : null, { r: 10, stroke: on ? W.line : null });
  R(g, 14, 14, 6, 20, col, { r: 3 }); T(g, 32, 7, n, { size: 15, weight: 700, color: on ? W.fg : W.muted }); T(g, 32, 27, s, { size: 12.5, color: W.muted }); });
const ap = G(fs, "add faction", 580, 8, 140, 32, null, { r: 8 }); IC(ap, "plus", 0, 6, 18, W.accent); TC(ap, 24, 0, 32, "Add faction", { size: 14, weight: 600, color: LINK });
// left: not assigned
const L = card(c, 40, 180, 300, 880, { name: "not assigned", fill: W.bg });
T(L, 16, 16, "Not assigned", { size: 15, weight: 700, color: W.fg }); count(L, 120, 16, "26", { fill: "#2B2414", color: W.warn });
search(L, 16, 48, 268, "Filter");
const groups = [["Bravo-6", [["BISHOP", "Kai Lund"], ["DRAKE", "Omar Haddad"], ["FINCH", "Lea Brandt"]]], ["Hill Country AS", [["HUSKY", "Tom Reed"], ["JAGUAR", "Rita Cho"]]], ["No club", [["RANGER", "Alex Moreno"], ["BOLT", "Sid Khan"], ["NOVA", "Liv Park"], ["COBRA", "Max Hill"]]]];
let gy = 102; groups.forEach(([gname, ms]) => { T(L, 16, gy, gname.toUpperCase() + "  ·  " + ms.length, { size: 11.5, weight: 700, color: W.muted, ls: 0.5 }); rlink(L, 284, gy - 1, "Move all", { size: 12.5 }); gy += 24;
  ms.forEach(([cs, nm]) => { const dragging = cs === "RANGER"; const r = G(L, "player: " + cs, 8, gy, 284, 38, dragging ? W.ink : null, { r: 8, stroke: dragging ? "#3A4050" : null });
    if (dragging) { r.strokes = SK("#3A4050", 1, { dash: true }); } else { IC(r, "grip", 6, 10, 18, "#4A5060", 3); T(r, 28, 10, cs, { size: 13.5, weight: 700, color: W.fg, font: MONO }); T(r, 110, 10, nm, { size: 13.5, color: W.muted }); }
    gy += 40; }); gy += 12; });
T(L, 16, gy + 6, "+ 17 more", { size: 13, color: W.muted });
// right: tree
const rx = 356, rw = 1152 - rx;
const cmd = card(c, rx, 180, rw, 64, { name: "command" });
IC(cmd, "star", 16, 21, 20, W.warn); T(cmd, 46, 12, "Command", { size: 15, weight: 700, color: W.fg }); T(cmd, 46, 34, "Faction leader BARON · HQ: BARON, ATLAS, ORACLE (radio)", { size: 13, color: W.muted });
rlink(cmd, rw - 16, 22, "Edit");
const pw = (rw - 16) / 2;
const plts = [["1st Platoon “Hammer”", "Leader KNOX · 27/30", [["1-1 Viper", [["VIPER", "Dana Ruiz", "SL"], ["SHADE", "Ed Cole"], ["MAKO", "Rae Lin"]], { count: 9, more: 6 }], ["1-2 Dagger", [["DUKE", "Sam Patel", "SL"], ["KITE", "Ivy Fox"]], { count: 8, more: 6, drop: true }], ["1-3 Saber", [["JUNO", "Mia Cruz", "SL"], ["ORCA", "Ray Wu"]], { count: 10, more: 8 }]]],
  ["2nd Platoon “Anvil”", "Leader no one yet · 7/30", [["2-1 Lance", [["LYNX", "Zoe Park", "SL"], ["PIKE", "Nat Bell"]], { count: 7, more: 5 }], ["2-2 Arrow", [["", ""]], { count: 0 }]]]];
plts.forEach(([pn, ps, squads], i) => { const px = rx + i * (pw + 16);
  const ph = G(c, "platoon: " + pn, px, 260, pw, 56, null);
  T(ph, 0, 4, pn, { size: 15.5, weight: 700, color: W.fg }); T(ph, 0, 28, ps, { size: 13, color: ps.includes("no one") ? W.warn : W.muted });
  IC(ph, "dots", pw - 24, 8, 20, W.muted);
  let sy = 260 + 60; squads.forEach(([sn, ms, o]) => { if (o.count === 0) { const e = G(c, "squad: " + sn + " (empty)", px, sy, pw, 92, null, { r: 10 }); e.strokes = SK("#3A4050", 1.5, { dash: true });
      T(e, 14, 12, sn, { size: 14.5, weight: 700, color: W.fg }); T(e, 14, 40, "Empty. Drag players here or pick a squad leader.", { size: 13, color: W.muted, w: pw - 28 }); sy += 104; return; }
    const sc = squadCard(c, px, sy, pw, sn, ms, o); sy += sc.height + 12; });
  const add = G(c, "add squad", px, sy, pw, 40, null, { r: 8 }); IC(add, "plus", 12, 11, 18, LINK); TC(add, 36, 0, 40, "Add squad", { size: 14, weight: 600, color: LINK }); });
const more = G(c, "more platoons", 1152 - 260, 920, 260, 26, null); TC(more, 0, 0, 26, "Scroll right: 3 more platoons →", { size: 13, weight: 600, color: LINK, w: 260, align: "right" });
dragGhost(c, rx + 300, 610, "RANGER", "Alex Moreno");
note(c, rx + pw + 16, 760, pw, "Ctrl/⌘-click to pick several, then Move to. Keyboard: Tab to a player, Space to pick, arrows to a squad, Enter to drop; every row also has Move to… in its ⋯ menu. A full squad (10) shows its count in amber and refuses drops.", "info");
const stale = G(c, "changed banner", 772, 120, 380, 40, "#18213A", { r: 8, stroke: "#2D4170" }); IC(stale, "refresh", 12, 10, 20, "#7FA6FF"); TC(stale, 42, 0, 40, "Sam Ortiz changed 2 squads just now.", { size: 13, color: W.fg }); rlink(stale, 368, 11, "Reload");
return b.name;
