// @page 06 · Players
// P03 Raven link states on a phone: Raven full (Raven's own waitlist), link closed, waiting for Raven staff.
const b = board("P03 · Raven full, closed, waiting — mobile 390", 2030, 0, 390, 1000);
let y = mHeader(b, { user: ["MO"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
T(c, 16, 16, SIDE.name, { size: 20, weight: 800, color: W.fg });
kicker(c, 16, 56, "Side full");
const k1 = card(c, 16, 80, 358, 196, { name: "state: Raven full" });
R(k1, 0, 0, 4, 196, FX.blu); T(k1, 18, 16, "Raven is full", { size: 16, weight: 700, color: W.fg });
T(k1, 18, 42, "BARON capped Raven at 200 and all are taken. Join Raven's waitlist and we email you if a place opens.", { size: 13.5, color: W.muted, w: 320, lh: 1.45 });
wBtn(k1, 18, 108, "Join Raven's waitlist", { w: 322, h: 40 }); T(k1, 18, 160, "Your event ticket is not affected.", { size: 12.5, color: W.muted, w: 322 });
kicker(c, 16, 296, "Closed");
const k2 = card(c, 16, 320, 358, 128, { name: "state: closed" });
iconTile(k2, 18, 18, "lock", W.muted, W.ink, 36); T(k2, 66, 16, "Raven's link closed on Dec 10", { size: 16, weight: 700, color: W.fg, w: 274 });
T(k2, 66, 42, "Ask BARON in Raven's Facebook group or group text for a late place.", { size: 13.5, color: W.muted, w: 274, lh: 1.45 });
kicker(c, 16, 468, "Waiting for approval");
const k3 = card(c, 16, 492, 358, 150, { name: "state: waiting" });
iconTile(k3, 18, 18, "hourglass", W.warn, "#2B2414", 36); T(k3, 66, 16, "Waiting for approval", { size: 16, weight: 700, color: W.fg, w: 274 });
T(k3, 66, 42, "You joined by link and are not on BARON's list. You see nothing of the plan until a leader approves; we email you.", { size: 13.5, color: W.muted, w: 274, lh: 1.45 });
link(k3, 66, 112, "Cancel my request", { size: 13.5, color: W.err });
mInApp(b, "blufor.hexception.com", "Facebook");
return b.name;
