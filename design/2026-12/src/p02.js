// @page 06 · Players
// P02 Join Raven on a phone, signed in already: account step is one line; no side picker, no ticket sale.
const b = board("P02 · Join Raven (signed in) — mobile 390", 1540, 0, 390, 1240);
let y = mHeader(b, { user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const hero = G(c, "hero", 0, 0, 390, 180, null); aerial(hero, 0, 0, 390, 180, 33); R(hero, 0, 0, 390, 180, "#0B0D12", { op: 0.72 });
R(hero, 16, 40, 5, 60, FX.blu, { r: 2.5 }); T(hero, 30, 36, "Join " + SIDE.name, { size: 24, weight: 800, color: "#FFFFFF", w: 340 }); T(hero, 30, 70, "BLUFOR · " + EV.name + " · Dec 12–13", { size: 14, color: "#E6E9EF" }); chip(hero, 16, 112, "Raven link open until Dec 10", "live", { dot: true });
const acc = card(c, 16, 196, 358, 60, { name: "account" }); ini(acc, 14, 14, "DR", 32); T(acc, 56, 10, "Signed in as Dana Ruiz", { size: 14, weight: 600, color: W.fg }); T(acc, 56, 31, "dana.ruiz@example.com", { size: 12.5, color: W.muted }); rlink(acc, 344, 20, "Not you?", { size: 13 });
const tk = card(c, 16, 276, 358, 170, { name: "ticket (outside)" });
IC(tk, "ext", 14, 16, 20, W.muted); T(tk, 44, 14, "Tickets: from the event", { size: 15, weight: 700, color: W.fg, w: 300 });
T(tk, 44, 40, "Buy on their site. Joining Raven does not sell or hold a ticket. 36 Raven places left.", { size: 13, color: W.muted, w: 300, lh: 1.45 });
link(tk, 44, 120, "kestrelranch.example/tickets ↗", { size: 14 });
const f = flow(470, 14);
f(wInput(c, 16, f.y, "Callsign", { w: 358, value: "VIPER", req: true, mono: true, hint: "Up to 32 characters. Free on Raven." }));
f(wInput(c, 16, f.y, "Team", { w: 358, value: "Bravo-6" }));
f(wInput(c, 16, f.y, "Ticket order number", { w: 358, placeholder: "Optional · from the event" }));
f(wInput(c, 16, f.y, "Emergency contact", { w: 358, value: "Luis Ruiz · (512) 555-0143", req: true, hint: "Only Raven's co-leaders see this." }));
wBtn(c, 16, f.y + 4, "Join Task Force Raven", { w: 358, h: 48 });
T(c, 16, f.y + 66, "Players on Raven see your name, callsign, team and squad. Raven's co-leaders and your unit leaders see your email.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
mUrl(b, PLAN_URL + "/join/raven-kestrel-ridge");
return b.name;
