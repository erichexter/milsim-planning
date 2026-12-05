// @page 03 · Home + start a plan
// C04 Plan my side, done: BARON lands in Raven's workspace with the recruiting link ready. Sharing leads with his
// Facebook group and group text (Hex 2026-12-05); the preview card is what Facebook and Messenger show. Discord is one
// option among several. Next steps are suggestions, not gates.
const b = board("C04 · Plan my side, done: Raven is ready — desktop 1440", 4620, 1100, 1440, 940);
pHeader(b);
const c = pSide(b, "Overview", { status: "Recruiting", statusKind: "open", items: NAV_FACTION.map(([i, t]) => [i, t]) });
T(c, 40, 30, "Raven is ready", { size: 28, weight: 800, color: W.fg });
T(c, 40, 74, "164 players from the ticket export · 17 places to claim · your link is live · nobody emailed yet.", { size: 15, color: W.muted });
const lk = card(c, 40, 116, 1112, 286, { name: "Raven link" });
chip(lk, 24, 22, "Open", "live", { dot: true }); T(lk, 100, 22, "Share Raven's link where your people are", { size: 16, weight: 700, color: W.fg });
const lf = G(lk, "link", 24, 62, 640, 44, W.ink, { r: 8, stroke: CTRL }); TC(lf, 14, 0, 44, PLAN_URL + "/join/raven-kestrel-ridge", { size: 14, color: W.fg, font: MONO }); IC(lf, "copy", 606, 12, 20, LINK);
wBtn(lk, 24, 120, "Copy link", { w: 140, icon: "copy" }); wBtn(lk, 176, 120, "QR code", { kind: "ghost", w: 130, icon: "qr" });
T(lk, 24, 176, "Share to", { size: 13, weight: 600, color: W.muted });
shareRow(lk, 24, 198, { items: [["users", "Facebook group", true], ["mail", "Group text", true], ["send", "Messenger", false], ["phone", "WhatsApp", false], ["share", "Discord", false]] });
T(lk, 24, 246, "Each player claims their name from your list, or joins as new.", { size: 12.5, color: W.muted });
linkPreview(lk, 720, 22, 368, { h: 240 });
T(c, 40, 424, "Next, when you are ready", { size: 17, weight: 700, color: W.fg });
const nx = [["mail", "Email the 147 players", "When your briefing is ready; they confirm their email, then they are in", "Email"], ["userPlus", "Send claim links to the 17 places", "Attendees with no email: message each their own link", "Claims"], ["layers", "Build your units", "Drag players into platoons and squads", "Units"], ["book", "Write the OPORD", "Situation, mission, comms, SOP; leaders' annex", "Briefing"], ["map", "Draw your AO", "On Satellite; put the event's PDF map under it to trace", "Map"]];
nx.forEach(([ic, t, s, a], i) => { const k = card(c, 40, 458 + i * 72, 1112, 62, { name: "next: " + t });
  iconTile(k, 16, 12, ic, W.fg, W.ink, 40); T(k, 72, 12, t, { size: 15, weight: 600, color: W.fg }); T(k, 72, 34, s, { size: 13, color: W.muted }); rlink(k, 1090, 22, a); });
return b.name;
