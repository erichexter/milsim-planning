// @page 06 · Players
// P05 Player event home on a phone: my assignment (unit card), countdown, pre-event checklist, my net.
// Kept from the RP0 player dashboard: the unit card, the countdown and the pre-op checklist (restyled to BLUFOR).
const b = board("P05 · My assignment (player home) — mobile 390", 3010, 0, 390, 1020);
let y = mHeader(b, { back: true, title: EV.name, sub: "Dec 12–13 · Kestrel Ranch", user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82 - 60, W.bg);
const u = card(c, 16, 16, 358, 150, { name: "my assignment (unit card)" });
R(u, 0, 0, 358, 5, FX.blu); iconTile(u, 16, 22, "shield", FX.bluFg, FX.bluBg, 44);
T(u, 72, 20, "1-1 Viper", { size: 19, weight: 800, color: W.fg }); T(u, 72, 48, "1st Platoon “Hammer” · Task Force Raven", { size: 13, color: W.muted, w: 270 });
chip(u, 16, 82, "Squad leader", "lime"); chip(u, 136, 82, "BLUFOR", "blu");
hr(u, 16, 116, 326); T(u, 16, 124, "Platoon leader KNOX · 9 in your squad", { size: 13, color: W.fg }); rlink(u, 342, 124, "Squad", { size: 13 });
const cd = card(c, 16, 178, 358, 92, { name: "countdown" });
kicker(cd, 16, 14, "Gate opens in"); T(cd, 16, 36, "6d 21:14:08", { size: 26, weight: 600, color: W.fg, font: MONO }); T(cd, 220, 44, "Sat Dec 12, 07:00", { size: 13, color: W.muted, w: 122, align: "right" });
const ck = card(c, 16, 282, 358, 262, { name: "before the event (checklist)" });
T(ck, 16, 14, "Before the event", { size: 16, weight: 700, color: W.fg }); T(ck, 260, 16, "3 of 5", { size: 13, color: W.muted, w: 82, align: "right" });
[["Read the briefing", true, "2 sections changed"], ["Accept the waiver", true, ""], ["Declare your loadout", true, "M4 AEG · 380 FPS"], ["Get BLUFOR Tracking and sign in", false, "Needed in the field"], ["Download the event map in Tracking", false, "From Fri Dec 11 (go-live)"]].forEach(([t, on, s], i) => { const ry = 48 + i * 42;
  R(ck, 16, ry + 2, 20, 20, on ? "#142A20" : W.panel, { r: 5, stroke: on ? W.ok : PH, sw: 1.5 }); if (on) IC(ck, "check", 18, ry + 4, 16, W.ok, 3);
  T(ck, 48, ry, t, { size: 14, color: on ? W.muted : W.fg, weight: on ? 400 : 600 }); if (s) T(ck, 48, ry + 19, s, { size: 12, color: i === 0 ? W.accent : W.muted }); });
const rn = card(c, 16, 556, 358, 112, { name: "my net" });
kicker(rn, 16, 14, "Your radio nets"); 
[["Viper (squad)", "148.300", "—"], ["Hammer (platoon)", "148.250", "148.750"]].forEach(([n, p, a], i) => { T(rn, 16, 40 + i * 30, n, { size: 14, color: W.fg }); T(rn, 190, 40 + i * 30, p, { size: 14, weight: 600, color: W.fg, font: MONO }); T(rn, 272, 40 + i * 30, a, { size: 14, color: W.muted, font: MONO }); });
link(c, 16, 684, "Ask to change squad or side", { size: 14 });
mPlayerTabs(b, "Home");
mUrl(b, PLAN_URL + "/e/kestrel-ridge");
return b.name;
