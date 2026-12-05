// @page 06 · Players
// P01 Join Task Force Raven (signed out, desktop): the faction leader's link. A player joins a SIDE, not the event:
// no side picker, no tickets (the event sells them; BARON only links there). The account is the shared BLUFOR account.
const b = board("P01 · Join Task Force Raven (faction link) — desktop 1440", 0, 0, 1440, 1180);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 1124, W.bg);
const hero = G(c, "hero", 0, 0, 1440, 300, null); aerial(hero, 0, 0, 1440, 300, 33); R(hero, 0, 0, 1440, 300, "#0B0D12", { op: 0.72 });
R(hero, 160, 74, 6, 92, FX.blu, { r: 3 });
T(hero, 184, 70, "BARON invites you to join BLUFOR", { size: 14, weight: 600, color: LIME });
T(hero, 184, 96, SIDE.name, { size: 44, weight: 800, color: "#FFFFFF" });
T(hero, 184, 158, "for " + EV.name + " · Sat Dec 12 – Sun Dec 13 · " + EV.where, { size: 16, color: "#E6E9EF" });
chip(hero, 184, 200, "Raven link open until Dec 10", "live", { dot: true });
const L = G(c, "about", 160, 340, 620, 760, null);
T(L, 0, 0, "About Task Force Raven", { size: 20, weight: 700, color: W.fg });
T(L, 0, 36, "We hold the ridge. 5 platoons, squads of 10, team-mates kept together. Comms on FRS/GMRS; bring a radio if you have one. Questions: ask in our Facebook group.", { size: 15, color: W.fg, w: 600, lh: 1.6 });
T(L, 0, 140, "Raven places", { size: 20, weight: 700, color: W.fg });
const k = card(L, 0, 176, 600, 100, { name: "Raven places" });
R(k, 0, 0, 600, 5, FX.blu); T(k, 18, 22, "36 places left on Raven", { size: 17, weight: 700, color: W.fg }); bar(k, 18, 60, 564, 164 / 200, { color: FX.blu }); T(k, 18, 74, "164 of 200 taken · waitlist when full", { size: 13, color: W.muted });
T(L, 0, 310, "Your ticket", { size: 20, weight: 700, color: W.fg });
const tk = card(L, 0, 346, 600, 112, { name: "ticket (outside)" });
IC(tk, "ext", 18, 20, 20, W.muted); T(tk, 50, 18, "Tickets: buy them from the event", { size: 15, weight: 600, color: W.fg });
T(tk, 50, 42, "BARON links the event's ticket page: kestrelranch.example/tickets. Joining Raven does not sell or hold a ticket.", { size: 13.5, color: W.muted, w: 530, lh: 1.45 });
T(L, 0, 492, "The event", { size: 20, weight: 700, color: W.fg });
T(L, 0, 528, "Kestrel Ranch runs the field, rules, waiver and gate. Raven's plan is for Raven players: joining both sides is not allowed at this event (BARON's rule). Raven is BLUFOR; you play against OPFOR.", { size: 14.5, color: W.fg, w: 600, lh: 1.55 });
const f = card(c, 820, 250, 460, 740, { name: "join form" });
T(f, 28, 26, "Join Raven", { size: 22, weight: 700, color: W.fg });
T(f, 28, 60, "1  Your BLUFOR account", { size: 14, weight: 700, color: W.muted });
T(f, 28, 84, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.", { size: 13, color: W.muted, w: 404, lh: 1.45 });
wInput(f, 28, 130, "Email", { w: 404, placeholder: "you@example.com" }); wInput(f, 28, 204, "Password", { w: 404, placeholder: "10 characters or more", suffix: "eye" });
T(f, 28, 274, "Have an account? Same form, we sign you in.", { size: 12.5, color: W.muted }); link(f, 300, 274, "Forgot password?", { size: 12.5 });
hr(f, 28, 306, 404);
T(f, 28, 324, "2  For Raven", { size: 14, weight: 700, color: W.muted });
wInput(f, 28, 352, "Name", { w: 196, placeholder: "Dana Ruiz", req: true }); wInput(f, 236, 352, "Callsign", { w: 196, placeholder: "VIPER", req: true, mono: true });
wInput(f, 28, 426, "Team", { w: 196, placeholder: "Optional" }); wInput(f, 236, 426, "Ticket order number", { w: 196, placeholder: "Optional" });
wInput(f, 28, 500, "Emergency contact", { w: 404, placeholder: "Name and phone", req: true, hint: "Only Raven's co-leaders see this." });
wBtn(f, 28, 600, "Continue: confirm my email", { w: 404, h: 46 });
T(f, 28, 662, "Players on Raven see your name, callsign, team and squad. Raven's co-leaders and your unit leaders see your email. OPFOR sees nothing.", { size: 12.5, color: W.muted, w: 404, lh: 1.45 });
return b.name;
