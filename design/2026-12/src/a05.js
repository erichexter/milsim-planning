// @page 02 · Family site + account
// Review 2: B2 (staff confirm their email before any role reaches Tracking), M5 (co-leaders can send and take over),
// Minor 3 (one name: co-leader).
// A05 Faction staff invite (M18): what a co-leader sees when BARON asks them to help plan Raven. Path A has no
// event-wide staff: each side's leader invites their own staff.
const b = board("A05 · Co-leader invite: confirm email, accept — desktop 1440", 5070, 2160, 1440, 900);
pHeader(b, { user: ["AT", "ATLAS"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 470, 60, 500, 720, { name: "invite card" });
wedge(k, 32, 32, 44);
T(k, 32, 96, "BARON asks you to co-lead Task Force Raven", { size: 24, weight: 800, color: W.fg, w: 436 });
T(k, 32, 166, EV.name + " · " + EV.date + " · Kestrel Ranch", { size: 14, color: W.muted, w: 436 });
const r = G(k, "role", 32, 200, 436, 128, W.ink, { r: 10 });
T(r, 16, 14, "As a co-leader you can", { size: 14, weight: 700, color: W.fg });
["Manage Raven's recruiting, roster and units", "Write Raven's briefing, map and radio nets", "Send Raven to Tracking, with your own account", "Take over Raven if BARON is silent for 72 hours"].forEach((l, i) => { IC(r, "check", 16, 42 + i * 21, 16, W.ok, 2.4); T(r, 40, 40 + i * 21, l, { size: 13.5, color: W.fg, w: 380 }); });
T(k, 32, 346, "Only Raven's plan. Nobody outside Raven's co-leaders can open it.", { size: 13.5, color: W.muted, w: 436, lh: 1.45 });
T(k, 32, 384, "Signed in as Jo Park (jo.park@example.com).", { size: 13.5, color: W.fg }); link(k, 32, 406, "Not you? Switch account");
const cf = G(k, "confirm email", 32, 440, 436, 132, "#18213A", { r: 10, stroke: W.accent });
T(cf, 16, 14, "1  Confirm your email first", { size: 14, weight: 700, color: W.fg });
T(cf, 16, 38, "A co-leader role reaches BLUFOR Tracking only for a confirmed email. We sent a code to jo.park@example.com.", { size: 13, color: W.fg, w: 404, lh: 1.4 });
wInput(cf, 16, 82, "", { w: 200, value: "481 205", mono: true, h: 36 }); link(cf, 232, 92, "Send a new code", { size: 13 });
T(k, 32, 590, "2", { size: 14, weight: 700, color: W.fg });
wBtn(k, 52, 582, "Confirm and accept", { w: 220, h: 44 }); wBtn(k, 284, 582, "Decline", { kind: "ghost", w: 120, h: 44 });
T(k, 32, 650, "Invite from BARON · expires in 14 days · BARON sees your answer.", { size: 12.5, color: W.muted });
return b.name;
