// @page 04 · Faction workspace
// R01 Roster (Raven only). Review 2: B2 (email confirmed or not; unconfirmed rows never carry a role into Tracking),
// M4 (joined by link), Minor 4 (Team), Minor 11 (Discord name).
const b = board("R01 · Roster (Raven) — desktop 1440", 0, 1200, 1440, 1040);
pHeader(b);
const c = pSide(b, "Roster");
pTitle(c, "Roster", "164 on Raven · 26 not in a squad · 23 emails not confirmed. Emails are shown to co-leaders and unit leaders only.");
wBtn(c, 1152 - 150, 30, "Add player", { w: 150, icon: "plus" });
wBtn(c, 1152 - 150 - 12 - 180, 30, "Paste or import", { kind: "ghost", w: 180, icon: "upload" });
wBtn(c, 1152 - 150 - 24 - 180 - 140, 30, "Export CSV", { kind: "ghost", w: 140, icon: "download" });
tabsRow(c, 40, 122, [["All", "164"], ["Not assigned", "26"], ["Email not confirmed", "23"], ["Joined by link", "6"], ["Waiting approval", "2"], ["Co-leaders", "2"]], "All", { w: 1112 });
search(c, 40, 180, 340, "Search name, callsign, email, team");
let fx = 392; for (const f of ["Platoon", "Squad", "Team", "Role", "Email"]) { const fb = filterBtn(c, fx, 180, f); fx += fb.width + 10; }
// bulk action bar (3 rows selected)
const bb = G(c, "bulk action bar", 40, 232, 1112, 48, "#18213A", { r: 10, stroke: "#2D4170" });
TC(bb, 16, 0, 48, "3 selected", { size: 14.5, weight: 700, color: W.fg });
wBtn(bb, 120, 8, "Move to…", { sm: true, h: 32, w: 110, icon: "move" }); wBtn(bb, 242, 8, "Set role", { sm: true, kind: "ghost", h: 32, w: 96 });
wBtn(bb, 350, 8, "Email link", { sm: true, kind: "ghost", h: 32, w: 112 }); wBtn(bb, 474, 8, "Remove", { sm: true, kind: "danger", h: 32, w: 90 });
rlink(bb, 1096, 15, "Clear selection", { size: 14 });
const cols = [["□", 48], ["Player", 262], ["Callsign", 130], ["Team", 180], ["Unit", 160], ["Role", 168], ["Email", 164]];
const rows = RAVEN.map((r, i) => [{ check: [0, 4, 8].includes(i) }, { t: r[0], sub: r[1], av: r[2].slice(0, 2), avFill: FX.bluBg, avColor: FX.bluFg }, { t: r[2], mono: true, weight: 700 }, r[3] === "—" ? { t: "—", color: W.muted } : r[3],
  r[5] === "—" ? { t: "Not assigned", color: W.warn } : r[5], r[6], { chip: ACCT[r[7]] ? [ACCT[r[7]][1], ACCT[r[7]][0]] : ["?", "muted"] }]);
table(c, 40, 292, 1112, cols, rows, { sel: [0, 4, 8], rh: 58 });
T(c, 40, 292 + 42 + 580 + 16, "Showing 1–10 of 164 here; 50 per page in the app", { size: 13, color: W.muted });
rlink(c, 1152, 292 + 42 + 580 + 16, "Next page →", { size: 13.5 });
return b.name;
