// @page 03 · Home + start a plan
// C03d Paste again: names already on the list (#1147). BARON pastes the Going list a second time, because two
// more people said yes. Four names match an open place on Raven (trim the ends, fold the case). The import does
// not decide alone: two people can share a name. It lists the matches and asks. "Skip these" is the default;
// "Add them anyway" keeps two real people with one name possible. A claimed or declined place never matches.
const b = board("C03d · Paste again: names already on the list — desktop 1440", 4620, 3400, 1440, 1080);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 1024, W.bg);
const X = 280;
T(c, X, 28, "Plan my side · Task Force Raven (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Bring your people", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Event", "Your side", "Your people"], 3, { w: 880 });
const opts = [["upload", "Ticket export", "Excel or CSV", false], ["text", "Paste names", "Facebook, group chat", true], ["file", "Google Form", "Sheet or CSV", false], ["share", "Discord", "Bot or channel list", false]];
opts.forEach(([ic, t, s, on], i) => { const k = G(c, "option: " + t, X + i * 224, 152, 212, 64, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 14, 22, on); IC(k, ic, 42, 22, 18, on ? LINK : W.muted); T(k, 68, 13, t, { size: 14, weight: 600, color: W.fg, w: 140 }); T(k, 68, 34, s, { size: 11.5, color: W.muted, w: 140 }); });
T(c, X, 236, "Copied from your Facebook event's \"Going\" list", { size: 13.5, weight: 600, color: W.fg });
const pz = G(c, "paste area", X, 260, 880, 140, W.ink, { r: 10, stroke: CTRL });
T(pz, 16, 12, "Omar Haddad\nTom Reed\nsam patel\nRae Lin\nJo Park\nLee Moss", { size: 12.5, color: W.fg, font: MONO, w: 840, lh: 1.55 });
// The question, in the middle of the import. Warn colours: nothing is wrong yet, but nothing is added until BARON answers.
const q = G(c, "already on the list", X, 416, 880, 248, W.warnBg || "#2A2414", { r: 12, stroke: W.warn, sw: 1 });
IC(q, "warn", 20, 20, 18, W.warn, 2.2);
T(q, 50, 17, "4 names are already on the list", { size: 15, weight: 700, color: W.fg });
T(q, 50, 42, "Each one matches an open place on Raven. Two people can share a name, so tell us which you mean.", { size: 13.5, color: W.muted, w: 800 });
T(q, 50, 74, "Omar Haddad · Tom Reed · Sam Patel · Rae Lin", { size: 14, weight: 600, color: W.fg, w: 800 });
const ch = [["Skip these", "Add only the 2 new names. Nobody appears twice.", true], ["Add them anyway", "Add all 6. Use this when a second person has the same name.", false]];
ch.forEach(([t, s, on], i) => { const k = G(q, "choice: " + t, 50 + i * 404, 112, 392, 76, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 14, 16, on); T(k, 44, 13, t, { size: 14, weight: 600, color: W.fg, w: 330 }); T(k, 44, 36, s, { size: 12.5, color: W.muted, w: 330, lh: 1.4 }); });
T(q, 50, 204, "A claimed place, a declined place or a place on OPFOR does not count as a match.", { size: 12.5, color: W.muted, w: 800 });
const rs = card(c, X, 680, 880, 128, { name: "what happens" });
T(rs, 20, 16, "6 lines → 6 names", { size: 15, weight: 700, color: W.fg });
[["check", W.ok, "2 new places on Raven: Jo Park, Lee Moss"], ["userPlus", LINK, "Share the Raven link in your Facebook group or group text: each player claims their name, adds their own email and callsign"]].forEach(([ic, col, l], i) => { IC(rs, ic, 20, 50 + i * 34, 18, col, 2.2); T(rs, 50, 48 + i * 34, l, { size: 13.5, color: W.fg, w: 800 }); });
actionBar(b, 1080 - 72, "Back", [["Create Raven", "primary"]], { x: X });
return b.name;
