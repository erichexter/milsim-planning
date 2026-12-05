// @page 06 · Players
// P06 Player event home, desktop: same content in two columns, plus announcements and a roster peek.
const b = board("P06 · My assignment (player home) — desktop 1440", 3500, 0, 1440, 900);
pHeader(b, { user: ["VR", "VIPER"] });
const c = pSide(b, "My assignment", { items: NAV_LEADER, goLive: false });
pTitle(c, "My assignment", null);
T(c, 40, 72, "Task Force Raven · you signed up Nov 21", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 260, 30, "Ask to change squad or side", { kind: "ghost", w: 260, icon: "swap" }); link(c, 1152 - 260 - 220, 40, "I can't come: give up my place", { color: W.err });
const u = card(c, 40, 116, 540, 180, { name: "unit card" });
R(u, 0, 0, 540, 5, FX.blu); iconTile(u, 24, 28, "shield", FX.bluFg, FX.bluBg, 52);
T(u, 92, 26, "1-1 Viper", { size: 24, weight: 800, color: W.fg }); T(u, 92, 60, "1st Platoon “Hammer” · Task Force Raven", { size: 14, color: W.muted });
chip(u, 24, 104, "Squad leader", "lime"); chip(u, 144, 104, "Raven", "blu");
hr(u, 24, 140, 492); T(u, 24, 150, "Platoon leader KNOX · faction leader BARON · 9 in your squad", { size: 13.5, color: W.fg });
const cd = card(c, 596, 116, 556, 180, { name: "countdown + checklist" });
kicker(cd, 24, 22, "Gate opens in"); T(cd, 24, 44, "6d 21:14:08", { size: 32, weight: 600, color: W.fg, font: MONO }); T(cd, 24, 90, "Sat Dec 12, 06:30 · game starts 09:00", { size: 13.5, color: W.muted });
T(cd, 300, 22, "Before the event · 2 of 3", { size: 13.5, weight: 700, color: W.fg });
[["Briefing read", true], ["Waiver accepted", true], ["BLUFOR Tracking on my phone", false]].forEach(([t, on], i) => { const ry = 50 + i * 24; if (on) IC(cd, "check", 300, ry + 1, 16, W.ok, 2.6); else E(cd, 301, ry + 2, 14, 14, null, { stroke: PH, sw: 1.5 }); T(cd, 324, ry, t, { size: 13.5, color: on ? W.muted : W.fg }); });
const sq = card(c, 40, 312, 540, 420, { name: "my squad" });
cardHead(sq, "Your squad · 1-1 Viper", { action: "Full roster" });
[["VIPER", "Dana Ruiz", "Squad leader"], ["SHADE", "Ed Cole", ""], ["MAKO", "Rae Lin", ""], ["WREN", "Al Diaz", "asked to move"], ["FLINT", "Ben Ortiz", ""], ["ROOK", "Ana Diaz", ""], ["+ 3 more", "", ""]].forEach(([cs, n, t], i) => { const ry = 58 + i * 48;
  T(sq, 20, ry, cs, { size: 14, weight: 700, color: cs.startsWith("+") ? W.muted : W.fg, font: cs.startsWith("+") ? FONT : MONO }); T(sq, 130, ry, n, { size: 14, color: W.muted }); if (t) T(sq, 360, ry, t, { size: 13, color: t.includes("asked") ? W.warn : W.muted, w: 160, align: "right" }); if (i < 6) hr(sq, 20, ry + 34, 500); });
const an = card(c, 596, 312, 556, 420, { name: "announcements" });
cardHead(an, "From the organizer");
[["Gate opens 06:30 Saturday (was 07:00)", "Dec 5 · pinned", "Chrono lines were long last time. Game start (09:00) does not change."], ["Comms plan published", "Dec 3", "Your nets: Viper FRS 8 (squad), Hammer FRS 1 (platoon)."]].forEach(([t, d, s], i) => { const ry = 58 + i * 110;
  T(an, 20, ry, t, { size: 15, weight: 700, color: W.fg }); T(an, 20, ry + 22, d, { size: 12.5, color: i === 0 ? W.warn : W.muted }); T(an, 20, ry + 44, s, { size: 14, color: W.fg, w: 516, lh: 1.5 }); if (i === 0) hr(an, 20, ry + 96, 516); });
return b.name;
