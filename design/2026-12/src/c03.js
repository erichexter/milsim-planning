// @page 03 · Home + start a plan
// C03 Plan my side 3 of 3: your people. Import is first-class. Review 2: M1 (real pastes: tab-separated cells from a
// sheet, a form's own headers, duplicate submissions, rows with no email or callsign), M2 (no email goes out unless
// BARON ticks it), M3 (one duplicate-callsign rule: imported, marked, fixed before the send), Minor 4 (Team), Nit 4.
const b = board("C03 · Plan my side 3 of 3: your people (paste or import) — desktop 1440", 3080, 1100, 1440, 1080);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 1024, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · Task Force Raven (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Bring your people", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 3, { w: 880 });
const opts = [["text", "Paste from a sheet, form or bot list", true], ["upload", "Upload a CSV or spreadsheet", false], ["link", "Start with just the Raven link", false]];
opts.forEach(([ic, t, on], i) => { const k = G(c, "option: " + t, X + i * 300, 152, 284, 64, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 16, 22, on); IC(k, ic, 48, 22, 20, on ? LINK : W.muted); T(k, 78, 14, t, { size: 14, weight: 600, color: W.fg, w: 196, lh: 1.3 }); });
const pz = G(c, "paste area", X, 236, 880, 150, W.ink, { r: 10, stroke: CTRL });
T(pz, 16, 12, "Timestamp   Email Address          Full name    What's your callsign?   Team      Discord\n12/01 18:02 dana.ruiz@example.com  Dana Ruiz    VIPER                   Bravo-6   viper#2211\n12/01 18:09 (blank)                Sam Patel    DUKE                    Bravo-6   duke\n12/01 19:40 kai.lund@example.com   Kai Lund     (blank)                 Bravo-6   bishop_tx\n… 172 more rows, pasted from Google Sheets (tab-separated)", { size: 12.5, color: W.fg, font: MONO, w: 848, lh: 1.6 });
const mt = card(c, X, 402, 880, 160, { name: "matched columns" });
T(mt, 20, 16, "Headers found · columns matched", { size: 15, weight: 700, color: W.fg }); rlink(mt, 860, 16, "Change");
[["Email Address", "Email", "sure"], ["Full name", "Name", "sure"], ["What's your callsign?", "Callsign", "sure"], ["Team", "Team", "sure"], ["Discord", "Discord name", "likely"], ["Timestamp", "(skip)", ""]].forEach(([a, bb, s], i) => { const x = 20 + (i % 3) * 284, y = 50 + Math.floor(i / 3) * 52;
  T(mt, x, y, a, { size: 13, color: W.muted, font: MONO }); T(mt, x, y + 20, "→ " + bb, { size: 14, color: bb === "(skip)" ? W.muted : W.fg }); if (s) chip(mt, x + 150, y + 20, s, s === "sure" ? "ok" : "warn"); });
const rs = card(c, X, 578, 880, 196, { name: "what happens" });
T(rs, 20, 16, "176 rows → 158 players", { size: 15, weight: 700, color: W.fg });
[["check", W.ok, "18 repeat submissions merged (same email or same name and Discord)"], ["check", W.ok, "141 players with an email: their place waits for them to confirm it"],
 ["userPlus", LINK, "17 names with no email: kept as places to claim; send each one a claim link"], ["warn", W.warn, "9 without a callsign pick one when they claim · 2 duplicate callsigns are imported and marked to fix"]].forEach(([ic, col, l], i) => { IC(rs, ic, 20, 50 + i * 34, 18, col, 2.2); T(rs, 50, 48 + i * 34, l, { size: 13.5, color: W.fg, w: 800 }); });
wCheck(c, X, 794, false, "Email the 141 players the Raven link now", { w: 600 });
T(c, X + 30, 818, "Off by default. You can email them later from Recruiting, after your briefing is ready.", { size: 12.5, color: W.muted, w: 800 });
actionBar(b, 1080 - 72, "Back", [["Create Raven", "primary"]], { x: X });
return b.name;
