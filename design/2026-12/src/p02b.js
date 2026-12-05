// @page 06 · Players
// P02b Confirm your email (B2). Planning confirms the email before an account may claim a place: a pasted row, a link
// join or a staff invite. Tracking's own confirmation is off in prod, so this is Planning's check. Then: a player on
// BARON's imported list is in at once; anyone else waits for approval and sees nothing of the plan until approved.
const b = board("P02b · Confirm your email, then in or waiting — mobile 390", 7070, 0, 390, 1000);
let y = mHeader(b, { back: true, title: "Confirm your email", sub: "Join Task Force Raven", user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
iconTile(c, 16, 16, "mail", LINK, "#18213A", 48);
T(c, 16, 80, "Check your email", { size: 22, weight: 800, color: W.fg });
T(c, 16, 114, "We sent a 6-digit code to dana.ruiz@example.com. It proves the address is yours, so nobody else can take your place on Raven.", { size: 14, color: W.muted, w: 358, lh: 1.5 });
["4", "8", "1", "", "", ""].forEach((d, i) => { const k = G(c, "digit " + (i + 1), 16 + i * 60, 196, 50, 58, W.panel, { r: 10, stroke: i === 3 ? W.accent : CTRL, sw: i === 3 ? 2 : 1 }); if (d) TC(k, 0, 0, 58, d, { size: 24, weight: 700, color: W.fg, w: 50, align: "center", font: MONO }); });
T(c, 16, 270, "Code works for 15 minutes.", { size: 13, color: W.muted }); link(c, 200, 270, "Send a new code", { size: 13 });
wBtn(c, 16, 306, "Confirm", { w: 358, h: 48 });
T(c, 16, 374, "Then", { size: 15, weight: 700, color: W.fg });
const a1 = card(c, 16, 404, 358, 112, { name: "outcome: on the list" });
IC(a1, "check", 16, 18, 20, W.ok, 2.4); T(a1, 46, 14, "On BARON's list: you are in", { size: 15, weight: 700, color: W.fg, w: 296 });
T(a1, 46, 40, "Your email was on Raven's imported roster. Your Raven page opens with the briefing and map.", { size: 13, color: W.muted, w: 296, lh: 1.45 });
const a2 = card(c, 16, 528, 358, 132, { name: "outcome: waiting" });
IC(a2, "hourglass", 16, 18, 20, W.warn); T(a2, 46, 14, "Not on the list: waiting for approval", { size: 15, weight: 700, color: W.fg, w: 296 });
T(a2, 46, 40, "BARON or a co-leader approves link joins. Until then you see only Raven's name and the event date, not the OPORD, map or nets.", { size: 13, color: W.muted, w: 296, lh: 1.45 });
mUrl(b, PLAN_URL + "/join/raven-kestrel-ridge/confirm");
return b.name;
