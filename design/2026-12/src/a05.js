// @page 02 · Family site + account
// A05 Faction staff invite (M18): what a co-leader sees when BARON asks them to help plan Raven. Path A has no
// event-wide staff: each side's leader invites their own staff.
const b = board("A05 · Faction staff invite: accept — desktop 1440", 5070, 2160, 1440, 900);
pHeader(b, { user: ["AT", "ATLAS"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 470, 80, 500, 580, { name: "invite card" });
wedge(k, 32, 32, 44);
T(k, 32, 96, "BARON asks you to help plan Task Force Raven", { size: 24, weight: 800, color: W.fg, w: 436 });
T(k, 32, 166, EV.name + " · " + EV.date + " · Kestrel Ranch", { size: 14, color: W.muted, w: 436 });
const r = G(k, "role", 32, 200, 436, 120, W.ink, { r: 10 });
T(r, 16, 14, "As Raven staff you can", { size: 14, weight: 700, color: W.fg });
["Manage Raven's recruiting, roster and units", "Write Raven's briefing, map points and radio nets", "Send Raven's updates to Tracking after BARON sends it"].forEach((l, i) => { IC(r, "check", 16, 42 + i * 24, 16, W.ok, 2.4); T(r, 40, 40 + i * 24, l, { size: 13.5, color: W.fg, w: 380 }); });
T(k, 32, 338, "Only Raven's plan. Nobody outside Raven staff can open it.", { size: 13.5, color: W.muted, w: 436, lh: 1.45 });
T(k, 32, 388, "Signed in as Jo Park (jo.park@example.com).", { size: 13.5, color: W.fg }); link(k, 32, 412, "Not you? Switch account");
wBtn(k, 32, 452, "Accept and open Raven", { w: 240, h: 44 }); wBtn(k, 284, 452, "Decline", { kind: "ghost", w: 120, h: 44 });
T(k, 32, 518, "Invite from BARON · expires in 14 days · BARON sees your answer.", { size: 12.5, color: W.muted });
return b.name;
