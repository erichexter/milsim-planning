// @page 06 · Players
// P02a Join Raven from a link posted in Discord, on a phone, no account (M11): account fields first, then name and callsign on
// the same page. No detour through a separate account page; callsign asked once.
const b = board("P02a · Join Raven, no account yet — mobile 390", 5040, 0, 390, 1400);
let y = mHeader(b, { signedOut: true });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const hero = G(c, "hero", 0, 0, 390, 150, null); aerial(hero, 0, 0, 390, 150, 33); R(hero, 0, 0, 390, 150, "#0B0D12", { op: 0.72 });
R(hero, 16, 30, 5, 58, FX.blu, { r: 2.5 }); T(hero, 30, 26, "Join " + SIDE.name, { size: 24, weight: 800, color: "#FFFFFF", w: 340 }); T(hero, 30, 60, "BLUFOR · " + EV.name + " · Dec 12–13", { size: 14, color: "#E6E9EF" }); chip(hero, 16, 104, "Open until Dec 10", "live", { dot: true });
T(c, 16, 170, "1  Your BLUFOR account", { size: 15, weight: 700, color: W.fg });
T(c, 16, 196, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with. New email? We make your account, then send a code to confirm it (P02b).", { size: 13, color: W.muted, w: 358, lh: 1.45 });
const f = flow(268, 12);
f(wInput(c, 16, f.y, "Email", { w: 358, value: "dana.ruiz@example.com" }));
f(wInput(c, 16, f.y, "Password", { w: 358, value: "••••••••••", suffix: "eye", hint: "10 characters or more." }));
T(c, 16, f.y + 6, "2  For Raven", { size: 15, weight: 700, color: W.fg }); f.y += 40;
f(wInput(c, 16, f.y, "Name", { w: 358, value: "Dana Ruiz", req: true }));
f(wInput(c, 16, f.y, "Callsign", { w: 358, value: "VIPER", req: true, mono: true, hint: "Up to 32 characters. Free on Raven." }));
f(wInput(c, 16, f.y, "Emergency contact", { w: 358, placeholder: "Name and phone", req: true, hint: "Only Raven's co-leaders see this." }));
wBtn(c, 16, f.y + 4, "Make my account and continue", { w: 358, h: 48 });
T(c, 16, f.y + 66, "Team and ticket order number are optional; add them later on your Raven page. Players on Raven see your name, callsign, team and squad. Raven's co-leaders and your unit leaders see your email.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
mUrl(b, PLAN_URL + "/join/raven-kestrel-ridge");
return b.name;
