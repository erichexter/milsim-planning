// @page 03 · Home + start a plan
// C03 Plan my side 3 of 3: your people. Import is a first-class step: leaders already have their people in a Discord
// or Google Form export or a spreadsheet. Paste or upload; columns are matched; the Raven link is created either way.
const b = board("C03 · Plan my side 3 of 3: your people (paste or import) — desktop 1440", 3080, 1100, 1440, 1000);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · Task Force Raven (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Bring your people", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 3, { w: 880 });
const opts = [["text", "Paste a Discord or Google Form export", true], ["upload", "Upload a CSV or spreadsheet", false], ["link", "Start with just the Raven link", false]];
opts.forEach(([ic, t, on], i) => { const k = G(c, "option: " + t, X + i * 300, 152, 284, 64, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 16, 22, on); IC(k, ic, 48, 22, 20, on ? LINK : W.muted); T(k, 78, 14, t, { size: 14, weight: 600, color: W.fg, w: 196, lh: 1.3 }); });
const pz = G(c, "paste area", X, 236, 880, 200, W.ink, { r: 10, stroke: CTRL });
T(pz, 16, 14, "Timestamp,Name,Callsign,Email,Club,Discord\n12/01 18:02,Dana Ruiz,VIPER,dana.ruiz@example.com,Bravo-6,viper#2211\n12/01 18:09,Sam Patel,DUKE,sam.p@example.com,Bravo-6,duke\n12/01 19:40,Kai Lund,BISHOP,kai.lund@example.com,Bravo-6,bishop_tx\n… 173 more rows", { size: 13, color: W.fg, font: MONO, w: 848, lh: 1.6 });
const mt = card(c, X, 452, 880, 176, { name: "matched columns" });
T(mt, 20, 18, "176 rows found · columns matched", { size: 15, weight: 700, color: W.fg }); rlink(mt, 860, 18, "Change");
[["Name", "Name"], ["Callsign", "Callsign"], ["Email", "Email"], ["Club", "Club"], ["Discord", "Discord name"], ["Timestamp", "(skip)"]].forEach(([a, bb], i) => { const x = 20 + (i % 3) * 284, y = 56 + Math.floor(i / 3) * 52;
  T(mt, x, y, a, { size: 13, color: W.muted, font: MONO }); T(mt, x, y + 20, "→ " + bb, { size: 14, color: bb === "(skip)" ? W.muted : W.fg }); });
note(c, X, 644, 880, "158 new players, 18 already on Raven are updated. 2 rows need a look (duplicate callsign VIPER, one email missing); you fix them after. Everyone gets an email with the Raven link.", "info");
actionBar(b, 1000 - 72, "Back", [["Skip for now", "ghost"], ["Create Raven", "primary"]], { x: X });
return b.name;
