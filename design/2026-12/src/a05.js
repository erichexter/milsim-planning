// @page 02 · Family site + account
// A05 Event staff invite (M18): what a co-organizer, faction leader or marshal sees. Invites go out at Publish
// (or "Send now" in Event staff), never while the event is a private draft without the organizer choosing.
const b = board("A05 · Event staff invite: accept — desktop 1440", 5070, 2160, 1440, 900);
pHeader(b, { user: ["GH", "GHOST"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 470, 80, 500, 560, { name: "invite card" });
wedge(k, 32, 32, 44);
T(k, 32, 96, "Hex asks you to lead Red Cell", { size: 24, weight: 800, color: W.fg, w: 436 });
T(k, 32, 136, EV.name + " · " + EV.date + " · Kestrel Ranch", { size: 14, color: W.muted, w: 436 });
const r = G(k, "role", 32, 176, 436, 120, W.ink, { r: 10 });
T(r, 16, 14, "As faction leader of Red Cell you can", { size: 14, weight: 700, color: W.fg });
["Manage Red Cell's roster, squads and change requests", "Write Red Cell's briefing sections, points and radio nets", "Send Red Cell's changes to Tracking after the event is sent"].forEach((l, i) => { IC(r, "check", 16, 42 + i * 24, 16, W.ok, 2.4); T(r, 40, 40 + i * 24, l, { size: 13.5, color: W.fg, w: 380 }); });
T(k, 32, 314, "You cannot see Task Force Raven's plans, and they cannot see yours.", { size: 13.5, color: W.muted, w: 436 });
T(k, 32, 362, "Signed in as Riley Shaw (riley.s@example.com).", { size: 13.5, color: W.fg }); link(k, 32, 386, "Not you? Switch account");
wBtn(k, 32, 420, "Accept and open the event", { w: 260, h: 44 }); wBtn(k, 304, 420, "Decline", { kind: "ghost", w: 120, h: 44 });
T(k, 32, 486, "Invite from Hex · expires in 14 days · Hex sees your answer.", { size: 12.5, color: W.muted });
return b.name;
