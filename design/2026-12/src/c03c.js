// @page 03 · Home + start a plan
// C03c Paste names (second import option, after the ticket export on C03). Hex 2026-12-05: planning lives in Facebook groups and group messaging, usually
// with no export. So "Paste names" leads: copied from a Facebook event's Going list, a group post's comments, or a
// group chat (Messenger, iMessage, GroupMe, WhatsApp, SMS). Profile noise is stripped. Then CSV / Google Form, then
// Discord. Names with no email become places to claim (C03b). Nothing is emailed unless BARON ticks it.
const b = board("C03c · Plan my side 3 of 3: paste names (Facebook Going list) — desktop 1440", 3080, 2300, 1440, 1080);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 1024, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · Task Force Raven (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Bring your people", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 3, { w: 880 });
const opts = [["upload", "Ticket export", "Excel or CSV", false], ["text", "Paste names", "Facebook, group chat", true], ["file", "Google Form", "Sheet or CSV", false], ["share", "Discord", "Bot or channel list", false]];
opts.forEach(([ic, t, s, on], i) => { const k = G(c, "option: " + t, X + i * 224, 152, 212, 64, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 14, 22, on); IC(k, ic, 42, 22, 18, on ? LINK : W.muted); T(k, 68, 13, t, { size: 14, weight: 600, color: W.fg, w: 140 }); T(k, 68, 34, s, { size: 11.5, color: W.muted, w: 140 }); });
T(c, X, 236, "Copied from your Facebook event's \"Going\" list", { size: 13.5, weight: 600, color: W.fg });
const pz = G(c, "paste area", X, 260, 430, 236, W.ink, { r: 10, stroke: CTRL });
T(pz, 16, 12, "Dana Ruiz\nGoing · 2 mutual friends\nMessage\nSam Patel\nGoing\nKai Lund\nGoing · Bravo-6 Airsoft\nAdd friend\nRae Lin\n… 214 more lines", { size: 12.5, color: W.fg, font: MONO, w: 400, lh: 1.55 });
const cl = G(c, "cleaned names", X + 450, 260, 430, 236, W.panel, { r: 10, stroke: W.line });
T(cl, 16, 12, "We keep the names", { size: 13.5, weight: 700, color: W.fg });
[["Dana Ruiz", "Bravo-6 Airsoft? kept as team"], ["Sam Patel", ""], ["Kai Lund", "team: Bravo-6 Airsoft"], ["Rae Lin", ""]].forEach(([n, s], i) => { IC(cl, "check", 16, 42 + i * 34, 16, W.ok, 2.4); T(cl, 40, 40 + i * 34, n, { size: 14, color: W.fg }); if (s) T(cl, 170, 41 + i * 34, s, { size: 12, color: W.muted, w: 240 }); });
T(cl, 16, 186, "Removed: \"Going\", \"2 mutual friends\", \"Message\", \"Add friend\", repeats.", { size: 12, color: W.muted, w: 400, lh: 1.4 });
const rs = card(c, X, 512, 880, 162, { name: "what happens" });
T(rs, 20, 16, "222 lines → 64 names", { size: 15, weight: 700, color: W.fg });
[["check", W.ok, "64 places on Raven, one per name. No emails needed from you."], ["userPlus", LINK, "Share the Raven link in your Facebook group or group text: each player claims their name, adds their own email and callsign"], ["warn", W.warn, "2 names appear twice (Chris M., Chris M.): kept once, check them on the next page"]].forEach(([ic, col, l], i) => { IC(rs, ic, 20, 50 + i * 34, 18, col, 2.2); T(rs, 50, 48 + i * 34, l, { size: 13.5, color: W.fg, w: 800 }); });
wCheck(c, X, 694, false, "Also paste emails, if you have them (from a Google Form or a sign-up sheet)", { w: 700 });
T(c, X, 728, "Have a sheet too? Add it next: CSV and Google Form rows join these names by name or email.", { size: 12.5, color: W.muted, w: 860 });
actionBar(b, 1080 - 72, "Back", [["Create Raven", "primary"]], { x: X });
return b.name;
