// @page 06 · Players
// P03 Sign-up states on a phone: side full (join waitlist), sign-up closed, and waiting for approval.
const b = board("P03 · Sign-up full, closed, waiting — mobile 390", 2030, 0, 390, 1000);
let y = mHeader(b, { user: ["MO"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
T(c, 16, 16, EV.name, { size: 20, weight: 800, color: W.fg });
kicker(c, 16, 56, "Side full");
const k1 = card(c, 16, 80, 358, 196, { name: "state: side full" });
R(k1, 0, 0, 4, 196, FX.red); T(k1, 18, 16, "Red Cell is full", { size: 16, weight: 700, color: W.fg });
T(k1, 18, 42, "200 of 200 places taken. Join the waitlist and we email you if a place opens, or pick the other side.", { size: 13.5, color: W.muted, w: 320, lh: 1.45 });
wBtn(k1, 18, 108, "Join the Red Cell waitlist", { w: 322, h: 40 }); wBtn(k1, 18, 150, "Sign up for Task Force Raven", { w: 322, h: 36, kind: "ghost", sm: true });
kicker(c, 16, 296, "Closed");
const k2 = card(c, 16, 320, 358, 128, { name: "state: closed" });
iconTile(k2, 18, 18, "lock", W.muted, W.ink, 36); T(k2, 66, 16, "Sign-up closed on Dec 10", { size: 16, weight: 700, color: W.fg, w: 274 });
T(k2, 66, 42, "Ask the organizer for a late place: ops@kestrelranch.example", { size: 13.5, color: W.muted, w: 274, lh: 1.45 });
kicker(c, 16, 468, "Waiting for approval");
const k3 = card(c, 16, 492, 358, 150, { name: "state: waiting" });
iconTile(k3, 18, 18, "hourglass", W.warn, "#2B2414", 36); T(k3, 66, 16, "Waiting for the organizer", { size: 16, weight: 700, color: W.fg, w: 274 });
T(k3, 66, 42, "You asked for Task Force Raven on Dec 2. You get an email when the organizer decides.", { size: 13.5, color: W.muted, w: 274, lh: 1.45 });
link(k3, 66, 112, "Cancel my sign-up", { size: 13.5, color: W.err });
mUrl(b, PLAN_URL + "/join/kestrel-ridge");
return b.name;
