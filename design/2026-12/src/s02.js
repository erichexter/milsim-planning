// @page 08 · Settings + states
// S02 Plan and billing: free during beta (milsim-site says "paid plans coming soon"); shows usage against future limits.
const b = board("S02 · Plan and billing (free during beta) — desktop 1440", 1540, 0, 1440, 900);
const c = pSettings(b, "Plan and billing");
T(c, 48, 32, "Plan and billing", { size: 26, weight: 700, color: W.fg });
const k = card(c, 48, 90, 760, 210, { name: "current plan" });
chip(k, 24, 24, "Beta", "lime"); T(k, 24, 60, "Free during beta", { size: 24, weight: 800, color: W.fg });
T(k, 24, 98, "BLUFOR Planning is in beta.", { size: 14.5, color: W.muted, w: 712, lh: 1.5 });
T(k, 24, 166, "No card on file.", { size: 13.5, color: W.fg });
T(c, 48, 330, "This year", { size: 17, weight: 700, color: W.fg });
const u = [["Events organized", "6", "this year"], ["Largest event", "312 players", "OP: KESTREL RIDGE"], ["Files stored", "1.2 GB", "Briefing and map files"]];
u.forEach(([l, v, s], i) => { const s1 = card(c, 48 + i * 256, 364, 244, 112, { name: "usage: " + l }); kicker(s1, 18, 16, l, { size: 11 }); T(s1, 18, 38, v, { size: 24, weight: 800, color: W.fg }); T(s1, 18, 76, s, { size: 13, color: W.muted }); });
return b.name;
