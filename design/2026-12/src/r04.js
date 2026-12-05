// @page 04 · Faction workspace
// R04 Import CSV, step 3: check. Review 2 M3: one duplicate-callsign rule everywhere (imported, marked, the later
// sign-up is asked to pick another; G01 blocks the send until unique). Callsigns Tracking cannot store are marked too.
// M2: no email unless ticked. Minor 5: numbers fit a 40-row re-import on Dec 3.
const b = board("R04 · Import CSV: check rows — desktop 1440", 4620, 1200, 1440, 960);
pHeader(b);
const c = pSide(b, "Roster");
pTitle(c, "Import players from a CSV", null, { crumb: "Roster ›" });
wizSteps(c, 40, 100, ["Upload", "Match columns", "Check", "Import"], 3, { w: 860 });
const sum = [["6", "new players", W.ok, "#142A20"], ["31", "updates and merged repeats", "#7FA6FF", "#18213A"], ["2", "callsigns to fix: imported, marked", W.warn, "#2B2414"], ["1", "error: not imported", W.err, "#2E1A1A"]];
const sw = (1112 - 36) / 4;
sum.forEach(([n, l, col, bg], i) => { const k = G(c, "summary: " + l, 40 + i * (sw + 12), 152, sw, 76, bg, { r: 10, stroke: col, sw: 1 });
  T(k, 16, 12, n, { size: 26, weight: 800, color: col }); T(k, 16, 48, l, { size: 13, color: W.fg, w: sw - 32 }); });
tabsRow(c, 40, 252, [["Callsigns to fix", "2"], ["Errors", "1"], ["Updates", "31"], ["New", "6"]], "Callsigns to fix", { w: 1112 });
const cols = [["Row", 70], ["Name", 210], ["Email", 260], ["Callsign", 140], ["What happens", 432]];
const rows = [
  [{ t: "18", mono: true, color: W.muted }, "Ben Kerr", "b.kerr@example.com", { t: "VIPER", mono: true, color: W.warn }, { t: "Imported. VIPER is Dana Ruiz's; Ben is asked to pick another.", color: W.fg }],
  [{ t: "33", mono: true, color: W.muted }, "Piotr Nowak", "p.nowak@example.com", { t: "ŻUBR", mono: true, color: W.warn }, { t: "Imported. Tracking cannot store Ż; we suggest ZUBR.", color: W.fg }],
];
table(c, 40, 306, 1112, cols, rows, { rh: 54 });
T(c, 40, 306 + 42 + 108 + 16, "One rule everywhere: a duplicate or unusable callsign never drops the player. It is marked, and the send to Tracking waits until every callsign on Raven is unique and storable.", { size: 13.5, color: W.muted, w: 1112 });
T(c, 40, 306 + 42 + 108 + 62, "Errors tab: row 27 has no name and no email, so there is nothing to keep.", { size: 13.5, color: W.muted, w: 1112 });
wCheck(c, 40, 590, false, "Email the 6 new players the Raven link now", { w: 600 });
T(c, 70, 614, "Off by default. They confirm their email, then they are in.", { size: 12.5, color: W.muted, w: 800 });
actionBar(b, 960 - 72, "Back", [["Cancel", "ghost"], ["Add 6, update 31", "primary"]], { x: 288, note: "1 row with an error is skipped" });
return b.name;
