// @page 06 · Players
// P02 Sign-up page on a phone, signed in already: account step is one line; side, callsign, waiver.
const b = board("P02 · Event sign-up (signed in) — mobile 390", 1540, 0, 390, 1240);
let y = mHeader(b, { user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const hero = G(c, "hero", 0, 0, 390, 180, null); aerial(hero, 0, 0, 390, 180, 33); R(hero, 0, 0, 390, 180, "#0B0D12", { op: 0.72 });
T(hero, 16, 40, EV.name, { size: 26, weight: 800, color: "#FFFFFF" }); T(hero, 16, 78, "Dec 12–13 · gate 06:30 · Kestrel Ranch", { size: 14, color: "#E6E9EF" }); chip(hero, 16, 112, "Open until Dec 10", "live", { dot: true });
const acc = card(c, 16, 196, 358, 60, { name: "account" }); ini(acc, 14, 14, "DR", 32); T(acc, 56, 10, "Signed in as Dana Ruiz", { size: 14, weight: 600, color: W.fg }); T(acc, 56, 31, "dana.ruiz@example.com", { size: 12.5, color: W.muted }); rlink(acc, 344, 20, "Not you?", { size: 13 });
T(c, 16, 280, "Choose a side", { size: 17, weight: 700, color: W.fg });
[["Task Force Raven", "36 places left", FX.blu, true], ["Red Cell", "52 places left", FX.red, false]].forEach(([n, s, col, on], i) => { const k = G(c, "side: " + n, 16, 312 + i * 70, 358, 62, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : W.line, sw: on ? 2 : 1 });
  radio(k, 14, 21, on); R(k, 46, 14, 4, 34, col, { r: 2 }); T(k, 60, 11, n, { size: 15, weight: 700, color: W.fg }); T(k, 60, 33, s, { size: 13, color: W.muted }); });
const f = flow(470, 14);
f(wInput(c, 16, f.y, "Callsign", { w: 358, value: "VIPER", req: true, mono: true, hint: "Up to 32 characters. Free on Task Force Raven." }));
f(wInput(c, 16, f.y, "Club", { w: 358, value: "Bravo-6" }));
f(wInput(c, 16, f.y, "Ticket or order number", { w: 358, placeholder: "TK-10293" }));
f(wInput(c, 16, f.y, "Emergency contact", { w: 358, value: "Luis Ruiz · (512) 555-0143", req: true, hint: "Only organizers see this." }));
f(wCheck(c, 16, f.y, true, "I have read and accept the field waiver", { w: 358 }));
wBtn(c, 16, f.y + 4, "Sign up", { w: 358, h: 48 });
T(c, 16, f.y + 66, "Players on your side see your name, callsign, club and squad. Organizers and your leaders see your email.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
mUrl(b, PLAN_URL + "/join/kestrel-ridge");
return b.name;
