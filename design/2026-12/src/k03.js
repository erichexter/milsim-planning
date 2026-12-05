// @page 09 · Path B: small-field annual event
// K03 Path B sign-up page: one page for the whole event. The field assigns sides, so players only say who they want
// to play with. In path A players join one side through its leader's link (P01).
const b = board("K03 · Path B: small-field annual event — sign-up page — desktop 1440", 3080, 0, 1440, 1240);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 1184, W.bg);
const hero = G(c, "hero", 0, 0, 1440, 300, null); aerial(hero, 0, 0, 1440, 300, 33); R(hero, 0, 0, 1440, 300, "#0B0D12", { op: 0.72 });
T(hero, 160, 70, "Cedar Hill Airsoft presents", { size: 14, weight: 600, color: LIME });
T(hero, 160, 96, "Winter Op 2027", { size: 44, weight: 800, color: "#FFFFFF" });
T(hero, 160, 158, "Sat Jan 16, 2027 · 10:00 – 15:00 · Cedar Hill Airsoft, Bastrop, TX", { size: 16, color: "#E6E9EF" });
chip(hero, 160, 200, "Sign-up open until Jan 15", "live", { dot: true });
const L = G(c, "about", 160, 340, 620, 820, null);
T(L, 0, 0, "About the event", { size: 20, weight: 700, color: W.fg });
T(L, 0, 36, "Our once-a-year winter op: five hours, two sides, 120 players. Pay at the gate ($30). Walk-ups welcome while places last.", { size: 15, color: W.fg, w: 600, lh: 1.6 });
T(L, 0, 140, "Places (sides set by the field)", { size: 20, weight: 700, color: W.fg });
[["BLUFOR", "Side 1", 12, FX.blu, "48 of 60 taken"], ["OPFOR", "Side 2", 12, FX.red, "48 of 60 taken"]].forEach(([n, s, left, col, t], i) => { const k = card(L, i * 308, 176, 292, 120, { name: "side: " + n });
  R(k, 0, 0, 292, 5, col); T(k, 18, 22, n, { size: 17, weight: 700, color: W.fg }); T(k, 18, 48, t, { size: 13, color: W.muted }); bar(k, 18, 78, 256, 1 - left / 60, { color: col }); T(k, 18, 92, left + " places left", { size: 13, weight: 600, color: W.fg }); });
T(L, 0, 328, "What you need", { size: 20, weight: 700, color: W.fg });
["Full-seal eye protection (ANSI Z87.1+)", "AEG max 400 FPS (0.20 g); DMR 450 FPS with 30 m minimum distance", "Optional: BLUFOR Tracking on your phone for the live map", "The field's waiver: read it at cedarhill.example/waiver; you sign it at the gate"].forEach((l, i) => { IC(L, "check", 0, 368 + i * 34, 18, W.ok, 2.4); T(L, 30, 366 + i * 34, l, { size: 14.5, color: W.fg, w: 570 }); });
T(L, 0, 528, "Organizer", { size: 20, weight: 700, color: W.fg }); T(L, 0, 562, "Cedar Hill Airsoft · Dee Marsh · events@cedarhill.example", { size: 14.5, color: W.fg });
// form card
const f = card(c, 820, 250, 460, 900, { name: "sign-up form" });
T(f, 28, 26, "Sign up", { size: 22, weight: 700, color: W.fg });
T(f, 28, 60, "1  Your BLUFOR account", { size: 14, weight: 700, color: W.muted });
T(f, 28, 84, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.", { size: 13, color: W.muted, w: 404, lh: 1.45 });
wInput(f, 28, 130, "Email", { w: 404, placeholder: "you@example.com" }); wInput(f, 28, 204, "Password", { w: 404, placeholder: "10 characters or more", suffix: "eye" });
T(f, 28, 274, "Have an account? Same form, we sign you in.", { size: 12.5, color: W.muted }); link(f, 300, 274, "Forgot password?", { size: 12.5 });
hr(f, 28, 306, 404);
T(f, 28, 324, "2  Event details", { size: 14, weight: 700, color: W.muted });
wLabel(f, 28, 352, "Side"); wSelect(f, 28, 372, 404, "The field assigns sides", { muted: true });
wInput(f, 28, 424, "Name", { w: 196, placeholder: "Dana Ruiz", req: true }); wInput(f, 236, 424, "Callsign", { w: 196, placeholder: "VIPER", req: true, mono: true });
wInput(f, 28, 498, "Team", { w: 196, placeholder: "Optional" }); wInput(f, 236, 498, "Play with (optional)", { w: 196, placeholder: "Callsign or name" });
wInput(f, 28, 572, "Emergency contact", { w: 404, placeholder: "Name and phone", req: true, hint: "Only the organizer sees this." });
link(f, 28, 680, "Read Cedar Hill's waiver (you sign it at the gate) ↗", { size: 13.5 });
T(f, 28, 708, "Bought a ticket on our site? You're already on the list: check your email.", { size: 12.5, color: W.muted, w: 404 });
wBtn(f, 28, 740, "Continue: confirm my email", { w: 404, h: 46 });
T(f, 28, 802, "Players on your side see your name, callsign, team and squad. The organizer and your leaders see your email.", { size: 12.5, color: W.muted, w: 404, lh: 1.45 });
return b.name;
