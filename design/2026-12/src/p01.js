// @page 06 · Players
// P01 Public sign-up page (signed out): event facts + the sign-up form; the account is the shared BLUFOR account.
const b = board("P01 · Event sign-up page (public link) — desktop 1440", 0, 0, 1440, 1240);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 1184, W.bg);
const hero = G(c, "hero", 0, 0, 1440, 300, null); aerial(hero, 0, 0, 1440, 300, 33); R(hero, 0, 0, 1440, 300, "#0B0D12", { op: 0.72 });
T(hero, 160, 70, "Kestrel Ranch presents", { size: 14, weight: 600, color: LIME });
T(hero, 160, 96, EV.name, { size: 44, weight: 800, color: "#FFFFFF" });
T(hero, 160, 158, "Sat Dec 12 – Sun Dec 13, 2026 · gate 06:30 · game 09:00 · " + EV.where, { size: 16, color: "#E6E9EF" });
chip(hero, 160, 200, "Sign-up open until Dec 10", "live", { dot: true });
const L = G(c, "about", 160, 340, 620, 820, null);
T(L, 0, 0, "About the event", { size: 20, weight: 700, color: W.fg });
T(L, 0, 36, "Two-day milsim on 600 acres. Task Force Raven holds the ridge; Red Cell has the town. Night op Saturday 19:00–23:00. Bring red lights and 2 L of water.", { size: 15, color: W.fg, w: 600, lh: 1.6 });
T(L, 0, 140, "Places left", { size: 20, weight: 700, color: W.fg });
[["Task Force Raven", "Side 1", 36, FX.blu, "164 of 200 taken"], ["Red Cell", "Side 2", 52, FX.red, "148 of 200 taken"]].forEach(([n, s, left, col, t], i) => { const k = card(L, i * 308, 176, 292, 120, { name: "side: " + n });
  R(k, 0, 0, 292, 5, col); T(k, 18, 22, n, { size: 17, weight: 700, color: W.fg }); T(k, 18, 48, t, { size: 13, color: W.muted }); bar(k, 18, 78, 256, 1 - left / 200, { color: col }); T(k, 18, 92, left + " places left", { size: 13, weight: 600, color: W.fg }); });
T(L, 0, 328, "What you need", { size: 20, weight: 700, color: W.fg });
["Full-seal eye protection (ANSI Z87.1+), face protection under 18", "AEG max 400 FPS (0.20 g); DMR 450 FPS with 30 m minimum distance", "BLUFOR Tracking on your phone, signed in with the account you use here", "Signed field waiver (you accept it in this form)"].forEach((l, i) => { IC(L, "check", 0, 368 + i * 34, 18, W.ok, 2.4); T(L, 30, 366 + i * 34, l, { size: 14.5, color: W.fg, w: 570 }); });
T(L, 0, 528, "Organizer", { size: 20, weight: 700, color: W.fg }); T(L, 0, 562, "Kestrel Ranch ops · ops@kestrelranch.example", { size: 14.5, color: W.fg });
// form card
const f = card(c, 820, 250, 460, 900, { name: "sign-up form" });
T(f, 28, 26, "Sign up", { size: 22, weight: 700, color: W.fg });
T(f, 28, 60, "1  Your BLUFOR account", { size: 14, weight: 700, color: W.muted });
T(f, 28, 84, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.", { size: 13, color: W.muted, w: 404, lh: 1.45 });
wInput(f, 28, 130, "Email", { w: 404, placeholder: "you@example.com" }); wInput(f, 28, 204, "Password", { w: 404, placeholder: "8 characters or more", suffix: "eye" });
T(f, 28, 274, "Have an account? Same form, we sign you in.", { size: 12.5, color: W.muted }); link(f, 300, 274, "Forgot password?", { size: 12.5 });
hr(f, 28, 306, 404);
T(f, 28, 324, "2  Event details", { size: 14, weight: 700, color: W.muted });
wLabel(f, 28, 352, "Side  *"); wSelect(f, 28, 372, 404, "Task Force Raven · 36 left");
wInput(f, 28, 424, "Name", { w: 196, placeholder: "Dana Ruiz", req: true }); wInput(f, 236, 424, "Callsign", { w: 196, placeholder: "VIPER", req: true, mono: true });
wInput(f, 28, 498, "Club", { w: 196, placeholder: "Optional" }); wInput(f, 236, 498, "Ticket or order number", { w: 196, placeholder: "TK-10293" });
wInput(f, 28, 572, "Emergency contact", { w: 404, placeholder: "Name and phone", req: true, hint: "Only organizers see this." });
wCheck(f, 28, 676, false, "I have read and accept the field waiver (opens in a new tab)", { w: 404 });
wBtn(f, 28, 740, "Sign up for OP: KESTREL RIDGE", { w: 404, h: 46 });
T(f, 28, 802, "Players on your side see your name, callsign, club and squad. Organizers and your leaders see your email.", { size: 12.5, color: W.muted, w: 404, lh: 1.45 });
return b.name;
