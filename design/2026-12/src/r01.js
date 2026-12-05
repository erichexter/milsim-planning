// @page 04 · Event workspace
// R01 Roster (organizer): one table for both factions, tabs for the common filters, bulk actions on selection.
const b = board("R01 · Roster — desktop 1440", 0, 1200, 1440, 1040);
pHeader(b);
const c = pSide(b, "Roster");
pTitle(c, "Roster", "312 players registered · 44 not assigned to a squad yet. Emails are shown to organizers and leaders only.");
wBtn(c, 1152 - 150, 30, "Add player", { w: 150, icon: "plus" });
wBtn(c, 1152 - 150 - 12 - 140, 30, "Import CSV", { kind: "ghost", w: 140, icon: "upload" });
wBtn(c, 1152 - 150 - 24 - 140 - 140, 30, "Export CSV", { kind: "ghost", w: 140, icon: "download" });
tabsRow(c, 40, 122, [["All", "312"], ["Not assigned", "44"], ["Task Force Raven", "164"], ["Red Cell", "148"], ["Not invited", "9"], ["Waitlist", "0"]], "All", { w: 1112 });
search(c, 40, 180, 340, "Search name, callsign, email or club");
let fx = 392; for (const f of ["Side", "Platoon", "Club", "Role", "Account"]) { const fb = filterBtn(c, fx, 180, f); fx += fb.width + 10; }
// bulk action bar (3 rows selected)
const bb = G(c, "bulk action bar", 40, 232, 1112, 48, "#18213A", { r: 10, stroke: "#2D4170" });
TC(bb, 16, 0, 48, "3 selected", { size: 14.5, weight: 700, color: W.fg });
wBtn(bb, 120, 8, "Move to…", { sm: true, h: 32, w: 110, icon: "move", disabled: true }); wBtn(bb, 242, 8, "Set role", { sm: true, kind: "ghost", h: 32, w: 96 });
wBtn(bb, 350, 8, "Send invite", { sm: true, kind: "ghost", h: 32, w: 112 }); wBtn(bb, 474, 8, "Remove", { sm: true, kind: "danger", h: 32, w: 90 });
T(bb, 580, 15, "Move works within one side: the selection has both.", { size: 13, color: W.warn });
rlink(bb, 1096, 15, "Clear selection", { size: 14 });
const cols = [["□", 48], ["Player", 232], ["Callsign", 120], ["Club", 160], ["Side", 150], ["Unit", 140], ["Role", 128], ["Account", 134]];
const rows = PLAYERS.map((r, i) => [{ check: [0, 4, 7].includes(i) }, { t: r[0], sub: r[1], av: r[2].slice(0, 2) }, { t: r[2], mono: true, weight: 700 }, r[3] === "—" ? { t: "—", color: W.muted } : r[3],
  { chip: [r[4] === "blu" ? "Raven" : "Red Cell", r[4]], dot: true }, r[5] === "—" ? { t: "Not assigned", color: W.warn } : r[5], r[6], { chip: ACCT[r[7]] ? [ACCT[r[7]][1], ACCT[r[7]][0]] : ["?", "muted"] }]);
table(c, 40, 292, 1112, cols, rows, { sel: [0, 4, 7], rh: 58 });
T(c, 40, 292 + 42 + 580 + 16, "Showing 1–10 of 312 here; 50 per page in the app", { size: 13, color: W.muted });
rlink(c, 1152, 292 + 42 + 580 + 16, "Next page →", { size: 13.5 });
return b.name;
