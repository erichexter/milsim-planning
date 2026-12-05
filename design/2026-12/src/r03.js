// @page 04 · Event workspace
// R03 Import CSV, step 2: match columns. Nothing is saved until step 4.
const b = board("R03 · Import CSV: match columns — desktop 1440", 3080, 1200, 1440, 960);
pHeader(b);
const c = pSide(b, "Roster");
pTitle(c, "Import players from a CSV", null, { crumb: "Roster ›" });
wizSteps(c, 40, 100, ["Upload", "Match columns", "Check", "Import"], 2, { w: 860 });
const fc = card(c, 40, 152, 1112, 64, { name: "file" });
IC(fc, "file", 18, 21, 22, W.muted); T(fc, 50, 14, "kestrel-registrations.csv", { size: 14.5, weight: 600, color: W.fg }); T(fc, 50, 35, "318 rows · 7 columns · uploaded just now", { size: 12.5, color: W.muted });
rlink(fc, 1092, 22, "Choose another file");
T(c, 40, 240, "Match each column in your file to a roster field. We guessed from the header names.", { size: 14.5, color: W.fg });
const cols = [["Column in your file", 260], ["Example values", 360], ["Roster field", 300], ["", 192]];
const sel = (v, req) => ({ t: v + "  ▾", weight: 600, color: v === "Do not import" ? W.muted : W.fg });
const rows = [
  [{ t: "full_name", mono: true }, { t: "Dana Ruiz, Marcus Lee, Sam Patel", color: W.muted }, sel("Name"), { chip: ["Required", "muted"] }],
  [{ t: "email", mono: true }, { t: "dana.ruiz@example.com, m.lee@…", color: W.muted }, sel("Email"), { chip: ["Required", "muted"] }],
  [{ t: "callsign", mono: true }, { t: "VIPER, KNOX, DUKE", color: W.muted }, sel("Callsign"), ""],
  [{ t: "team", mono: true }, { t: "Bravo-6, Bravo-6, Hill Country AS", color: W.muted }, sel("Team"), ""],
  [{ t: "side_pref", mono: true }, { t: "BLUFOR, BLUFOR, OPFOR", color: W.muted }, sel("Faction preference"), { t: "BLUFOR → Raven, OPFOR → Red Cell", color: W.muted, size: 12.5 }],
  [{ t: "ticket_no", mono: true }, { t: "TK-10293, TK-10294", color: W.muted }, sel("Ticket number"), ""],
  [{ t: "t_shirt", mono: true }, { t: "L, M, XL", color: W.muted }, sel("Do not import"), ""],
];
table(c, 40, 270, 1112, cols, rows, { rh: 54 });
note(c, 40, 270 + 42 + 7 * 54 + 20, 1112, "Rows with the same email as a player already on the roster update that player (they are not added twice). You see every change on the next step.", "info");
actionBar(b, 960 - 72, "Back", [["Cancel", "ghost"], ["Check 318 rows", "primary"]], { x: 288 });
return b.name;
