// @page 03 · Home + start a plan
// C03 Plan my side 3 of 3: your people. Hex 2026-12-05: "most of the purchasing stuff produces some sort of Excel or
// CSV." So the ticket export is the first and best option: it usually has names AND emails. The leader gets it from
// the promoter or from their own ticket sales; Planning never sells tickets. .xlsx, .xls and .csv; columns matched
// automatically (order, buyer vs attendee, ticket type, team/side); a side filter keeps Raven's rows; payment columns
// are ignored and never stored. Then paste names (C03c), Google Form, Discord.
const b = board("C03 · Plan my side 3 of 3: your people (ticket export) — desktop 1440", 3080, 1100, 1440, 1100);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 1044, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · Task Force Raven (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Bring your people", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 3, { w: 880 });
const opts = [["upload", "Ticket export", "Excel or CSV · best", true], ["text", "Paste names", "Facebook, group chat", false], ["file", "Google Form", "Sheet or CSV", false], ["share", "Discord", "Bot or channel list", false]];
opts.forEach(([ic, t, s, on], i) => { const k = G(c, "option: " + t, X + i * 224, 152, 212, 64, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 14, 22, on); IC(k, ic, 42, 22, 18, on ? LINK : W.muted); T(k, 68, 13, t, { size: 14, weight: 600, color: W.fg, w: 140 }); T(k, 68, 34, s, { size: 11.5, color: W.muted, w: 140 }); });
const fc = G(c, "file", X, 232, 880, 52, W.panel, { r: 10, stroke: W.line });
IC(fc, "file", 16, 15, 22, W.muted); T(fc, 48, 8, "kestrel-ridge-tickets.xlsx", { size: 14.5, weight: 600, color: W.fg }); T(fc, 48, 28, "300 rows · sheet \"Orders\" · from Kestrel Ranch Events", { size: 12.5, color: W.muted }); rlink(fc, 864, 16, "Choose another file");
const mt = card(c, X, 298, 880, 196, { name: "matched columns" });
T(mt, 20, 14, "Columns matched", { size: 15, weight: 700, color: W.fg }); rlink(mt, 860, 14, "Change");
[["Order #", "Order", "sure"], ["Buyer name / Buyer email", "Who paid", "sure"], ["Attendee name / email", "Player name, email", "sure"], ["Ticket type", "Ticket type (kept)", "sure"], ["Team", "Side filter", "sure"], ["Amount · Card last 4", "Ignored, never stored", ""]].forEach(([a, bb, s], i) => { const x = 20 + (i % 3) * 284, y = 46 + Math.floor(i / 3) * 70;
  T(mt, x, y, a, { size: 12.5, color: W.muted, font: MONO, w: 270 }); T(mt, x, y + 20, "→ " + bb, { size: 14, color: s ? W.fg : W.err }); if (s) chip(mt, x + 4, y + 44, s, "ok"); });
const sf = G(c, "side filter", X, 508, 880, 48, "#18213A", { r: 10, stroke: W.accent });
IC(sf, "filter", 16, 14, 20, LINK); TC(sf, 46, 0, 48, "Import only rows where Team = BLUFOR  ·  164 of 300 rows", { size: 14.5, weight: 600, color: W.fg }); rlink(sf, 864, 14, "Change");
const sp = card(c, X, 570, 880, 150, { name: "one buyer, several tickets" });
T(sp, 20, 14, "One buyer, 3 tickets → 3 players", { size: 15, weight: 700, color: W.fg });
T(sp, 20, 40, "Order 10293 · Dana Ruiz (buyer) · 3 × Weekend ticket · Team BLUFOR", { size: 13, color: W.muted, font: MONO, w: 840 });
[["Dana Ruiz", "dana.ruiz@example.com", "player"], ["Luis Ruiz", "luis.r@example.com", "player"], ["Ana Ruiz", "no attendee email", "place to claim"]].forEach(([n, e, s], i) => { const x = 20 + i * 284; R(sp, x, 70, 268, 60, W.ink, { r: 8 }); T(sp, x + 12, 80, n, { size: 14, weight: 600, color: W.fg }); T(sp, x + 12, 102, e + " · " + s, { size: 12, color: s === "player" ? W.muted : W.warn, w: 250 }); });
const rs = card(c, X, 734, 880, 120, { name: "what happens" });
T(rs, 20, 14, "164 BLUFOR rows → 164 players", { size: 15, weight: 700, color: W.fg });
T(rs, 20, 42, "147 with their own email · 17 with no attendee email become places to claim (we never use the buyer's email for them) · 2 callsigns to pick later.", { size: 13.5, color: W.fg, w: 840, lh: 1.45 });
T(rs, 20, 84, "Got this file from the promoter, or from your own ticket sales. Planning never sells tickets.", { size: 12.5, color: W.muted, w: 840 });
wCheck(c, X, 870, false, "Email the 147 players the Raven link now", { w: 600 });
T(c, X + 30, 894, "Off by default. Or skip the file and just share the link.", { size: 12.5, color: W.muted, w: 800 });
actionBar(b, 1100 - 72, "Back", [["Create Raven", "primary"]], { x: X });
return b.name;
