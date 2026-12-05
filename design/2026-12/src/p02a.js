// @page 06 · Players
// P02a Sign-up from a texted link, on a phone, no account (M11): account fields first, then name, side and questions on
// the same page. No detour through a separate account page; callsign asked once.
const b = board("P02a · Event sign-up, no account yet — mobile 390", 5040, 0, 390, 1400);
let y = mHeader(b, { signedOut: true });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const hero = G(c, "hero", 0, 0, 390, 150, null); aerial(hero, 0, 0, 390, 150, 33); R(hero, 0, 0, 390, 150, "#0B0D12", { op: 0.72 });
T(hero, 16, 30, EV.name, { size: 26, weight: 800, color: "#FFFFFF" }); T(hero, 16, 68, "Dec 12–13 · gate 06:30 · Kestrel Ranch", { size: 14, color: "#E6E9EF" }); chip(hero, 16, 104, "Open until Dec 10", "live", { dot: true });
T(c, 16, 170, "1  Your BLUFOR account", { size: 15, weight: 700, color: W.fg });
T(c, 16, 196, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with. New email? We make your account when you sign up.", { size: 13, color: W.muted, w: 358, lh: 1.45 });
const f = flow(268, 12);
f(wInput(c, 16, f.y, "Email", { w: 358, value: "dana.ruiz@example.com" }));
f(wInput(c, 16, f.y, "Password", { w: 358, value: "••••••••••", suffix: "eye", hint: "8 characters or more." }));
T(c, 16, f.y + 6, "2  For this event", { size: 15, weight: 700, color: W.fg }); f.y += 40;
f(wInput(c, 16, f.y, "Name", { w: 358, value: "Dana Ruiz", req: true }));
f.y += 20;
[["Task Force Raven", "36 places left", FX.blu, true], ["Red Cell", "52 places left", FX.red, false]].forEach(([n, s, col, on], i) => { const k = G(c, "side: " + n, 16, f.y + i * 60, 358, 52, on ? "#18213A" : W.panel, { r: 10, stroke: on ? W.accent : CTRL, sw: on ? 2 : 1 });
  radio(k, 14, 16, on); R(k, 46, 10, 4, 32, col, { r: 2 }); T(k, 60, 8, n, { size: 15, weight: 700, color: W.fg }); T(k, 60, 29, s, { size: 12.5, color: W.muted }); });
T(c, 16, f.y - 20, "Side  *", { size: 13, weight: 500, color: W.muted }); f.y += 130;
f(wInput(c, 16, f.y, "Callsign", { w: 358, value: "VIPER", req: true, mono: true, hint: "Up to 32 characters. Free on Task Force Raven." }));
f(wInput(c, 16, f.y, "Emergency contact", { w: 358, placeholder: "Name and phone", req: true, hint: "Only organizers see this." }));
f(wCheck(c, 16, f.y, true, "I have read and accept the field waiver", { w: 358 }));
wBtn(c, 16, f.y + 4, "Make my account and sign up", { w: 358, h: 48 });
T(c, 16, f.y + 66, "Club and ticket number are optional; you can add them on your event page. Players on your side see your name, callsign, club and squad. Organizers and your leaders see your email.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
mUrl(b, PLAN_URL + "/join/kestrel-ridge");
return b.name;
