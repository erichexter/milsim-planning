// @page 03 · Home + start a plan
// C04 Plan my side, done: BARON lands in Raven's workspace with the recruiting link ready and the import applied.
// About two minutes from "Plan my side". Next steps are suggestions, not gates.
const b = board("C04 · Plan my side, done: Raven is ready — desktop 1440", 4620, 1100, 1440, 900);
pHeader(b);
const c = pSide(b, "Overview", { status: "Recruiting", statusKind: "open", items: NAV_FACTION.map(([i, t]) => [i, t]) });
T(c, 40, 30, "Raven is ready", { size: 28, weight: 800, color: W.fg });
T(c, 40, 74, "158 players from your paste · 17 places to claim · 2 callsigns to fix · your link is live · nobody emailed yet.", { size: 15, color: W.muted });
const lk = card(c, 40, 120, 1112, 140, { name: "Raven link" });
chip(lk, 24, 22, "Open", "live", { dot: true }); T(lk, 100, 22, "Raven link: post it in your Discord", { size: 16, weight: 700, color: W.fg });
const lf = G(lk, "link", 24, 62, 640, 44, W.ink, { r: 8, stroke: CTRL }); TC(lf, 14, 0, 44, PLAN_URL + "/join/raven-kestrel-ridge", { size: 14, color: W.fg, font: MONO }); IC(lf, "copy", 606, 12, 20, LINK);
wBtn(lk, 680, 65, "Copy link", { w: 140, icon: "copy" }); wBtn(lk, 832, 65, "QR code", { kind: "ghost", w: 130, icon: "qr" });
T(c, 40, 290, "Next, when you are ready", { size: 17, weight: 700, color: W.fg });
const nx = [["mail", "Email the 141 you imported", "When your briefing is ready; they confirm their email, then they are in", "Email"], ["userPlus", "Send 17 claim links", "Names with no email: DM each player their own link", "Claims"], ["inbox", "Fix 2 duplicate callsigns", "VIPER and GHOST appear twice; we ask the later sign-up to pick another", "Roster"], ["layers", "Build your units", "Drag players into platoons and squads", "Units"], ["book", "Write the OPORD", "Situation, mission, comms, SOP; leaders' annex", "Briefing"], ["map", "Draw your AO", "On Satellite; put the event's PDF map under it to trace", "Map"]];
nx.forEach(([ic, t, s, a], i) => { const k = card(c, 40, 324 + i * 72, 1112, 62, { name: "next: " + t });
  iconTile(k, 16, 12, ic, W.fg, W.ink, 40); T(k, 72, 12, t, { size: 15, weight: 600, color: W.fg }); T(k, 72, 34, s, { size: 13, color: W.muted }); rlink(k, 1090, 22, a); });
return b.name;
