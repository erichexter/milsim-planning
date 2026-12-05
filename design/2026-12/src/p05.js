// @page 06 · Players
// P05 Player event home on a phone: my assignment (unit card), countdown, pre-event checklist, my net.
// Kept from the RP0 player dashboard: the unit card, the countdown and the pre-op checklist (restyled to BLUFOR).
const b = board("P05 · My assignment (player home) — mobile 390", 3010, 0, 390, 1020);
let y = mHeader(b, { back: true, title: EV.name, sub: "Dec 12–13 · Kestrel Ranch", user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82 - 60, W.bg);
const u = card(c, 16, 16, 358, 150, { name: "my assignment (unit card)" });
R(u, 0, 0, 358, 5, FX.blu); iconTile(u, 16, 22, "shield", FX.bluFg, FX.bluBg, 44);
T(u, 72, 20, "1-1 Viper", { size: 19, weight: 800, color: W.fg }); T(u, 72, 48, "1st Platoon “Hammer” · Task Force Raven", { size: 13, color: W.muted, w: 270 });
chip(u, 16, 82, "Squad leader", "lime"); chip(u, 136, 82, "Raven", "blu");
hr(u, 16, 116, 326); T(u, 16, 124, "Platoon leader KNOX · 9 in your squad", { size: 13, color: W.fg }); rlink(u, 342, 124, "Squad", { size: 13 });
const cd = card(c, 16, 178, 358, 92, { name: "countdown" });
kicker(cd, 16, 14, "Gate opens in"); T(cd, 16, 36, "6d 21:14:08", { size: 26, weight: 600, color: W.fg, font: MONO }); T(cd, 220, 44, "Sat Dec 12, 06:30", { size: 13, color: W.muted, w: 122, align: "right" });
const ck = card(c, 16, 282, 358, 220, { name: "before the event (checklist)" });
T(ck, 16, 14, "Before the event", { size: 16, weight: 700, color: W.fg }); T(ck, 260, 16, "2 of 3", { size: 13, color: W.muted, w: 82, align: "right" });
[["Read the briefing", true, "2 sections changed"], ["Read what to bring", true, ""], ["I have BLUFOR Tracking on my phone", false, "Tick it yourself · download the map when Raven is sent"]].forEach(([t, on, s], i) => { const ry = 48 + i * 42;
  R(ck, 16, ry + 2, 20, 20, on ? "#142A20" : W.panel, { r: 5, stroke: on ? W.ok : PH, sw: 1.5 }); if (on) IC(ck, "check", 18, ry + 4, 16, W.ok, 3);
  T(ck, 48, ry, t, { size: 14, color: on ? W.muted : W.fg, weight: on ? 400 : 600 }); if (s) T(ck, 48, ry + 19, s, { size: 12, color: i === 0 ? LINK : W.muted, w: 290 }); });
const rn = card(c, 16, 514, 358, 112, { name: "my net" });
kicker(rn, 16, 14, "Your radio nets"); 
[["Viper (squad)", "FRS 8", "—"], ["Hammer (platoon)", "FRS 1", "FRS 2"]].forEach(([n, p, a], i) => { T(rn, 16, 40 + i * 30, n, { size: 14, color: W.fg }); T(rn, 190, 40 + i * 30, p, { size: 14, weight: 600, color: W.fg, font: MONO }); T(rn, 272, 40 + i * 30, a, { size: 14, color: W.muted, font: MONO }); });
link(c, 16, 646, "Ask to change squad", { size: 14 }); link(c, 16, 680, "I can't come: give up my place", { size: 14, color: W.err });
T(c, 16, 712, "Playing for the other side? Give up your place here first.", { size: 12.5, color: W.muted, w: 358 });
mPlayerTabs(b, "Home");
mUrl(b, PLAN_URL + "/f/raven-kestrel-ridge");
return b.name;
