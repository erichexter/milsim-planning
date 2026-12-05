// @page 04 · Event workspace
// R04 Import CSV, step 3: check. Errors, warnings and updates are shown before the import.
const b = board("R04 · Import CSV: check rows — desktop 1440", 4620, 1200, 1440, 960);
pHeader(b);
const c = pSide(b, "Roster");
pTitle(c, "Import players from a CSV", null, { crumb: "Roster ›" });
wizSteps(c, 40, 100, ["Upload", "Match columns", "Check", "Import"], 3, { w: 860 });
const sum = [["296", "new players", W.ok, "#142A20"], ["15", "updates to players on the roster", "#7FA6FF", "#18213A"], ["4", "warnings: import anyway", W.warn, "#2B2414"], ["3", "errors: not imported", W.err, "#2E1A1A"]];
const sw = (1112 - 36) / 4;
sum.forEach(([n, l, col, bg], i) => { const k = G(c, "summary: " + l, 40 + i * (sw + 12), 152, sw, 76, bg, { r: 10, stroke: col, sw: 1 });
  T(k, 16, 12, n, { size: 26, weight: 800, color: col }); T(k, 16, 48, l, { size: 13, color: W.fg, w: sw - 32 }); });
tabsRow(c, 40, 252, [["Errors", "3"], ["Warnings", "4"], ["Updates", "15"], ["New", "296"]], "Errors", { w: 1112 });
const cols = [["Row", 70], ["Name", 210], ["Email", 260], ["Callsign", 140], ["Problem", 432]];
const rows = [
  [{ t: "41", mono: true, color: W.muted }, "Jordan Fry", { t: "jordan.fry@example", color: W.err }, { t: "WOLF", mono: true }, { t: "Email is not complete (no domain ending such as .com)", color: W.err }],
  [{ t: "207", mono: true, color: W.muted }, { t: "(empty)", color: W.err }, "tyler.k@example.com", { t: "—", color: W.muted }, { t: "Name is empty", color: W.err }],
  [{ t: "88", mono: true, color: W.muted }, "Ben Kerr", "b.kerr@example.com", { t: "GHOST", mono: true, color: W.err }, { t: "GHOST is taken on Red Cell (Riley Shaw, row 214)", color: W.err }],
];
table(c, 40, 306, 1112, cols, rows, { rh: 54 });
T(c, 40, 306 + 42 + 162 + 16, "Fix these rows in your file and import it again, or import now and add them by hand later. Updates keep values players set themselves (callsign, club) unless you choose otherwise.", { size: 13.5, color: W.muted, w: 1112 });
link(c, 40, 306 + 42 + 162 + 62, "Download the 3 rows with errors (CSV)", { size: 14 });
note(c, 40, 606, 1112, "New players get an invite email to make a BLUFOR account (the same account works in BLUFOR Tracking). You can turn the email off and send it later from the roster.", "info");
wCheck(c, 40, 676, true, "Send the invite email now", { w: 400 });
actionBar(b, 960 - 72, "Back", [["Cancel", "ghost"], ["Add 300, update 15", "primary"]], { x: 288, note: "3 rows with errors are skipped" });
return b.name;
