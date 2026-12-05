// @page 04 · Event workspace
// H03 Factions & units, read-only (platoon leader KNOX): the whole structure, no drag handles, emails visible to leaders.
const b = board("H03 · Factions & units, view only (leader) — desktop 1440", 2030, 2400, 1440, 900);
pHeader(b, { user: ["KN", "KNOX"] });
const c = pSide(b, "Factions & units", { items: NAV_LEADER, goLive: false });
pTitle(c, "Factions & units", null);
const vb = G(c, "view only banner", 40, 76, 1112, 44, "#18213A", { r: 10, stroke: "#2D4170" });
IC(vb, "eye", 14, 12, 20, "#7FA6FF"); TC(vb, 44, 0, 44, "View only. You lead 1st Platoon “Hammer”. The organizer and your faction leader change assignments; players ask with a change request.", { size: 13.5, color: W.fg, w: 1040 });
const pw = (1112 - 32) / 3;
const sq = [["1-1 Viper", [["VIPER", "Dana Ruiz", "SL"], ["SHADE", "Ed Cole"], ["MAKO", "Rae Lin"], ["WREN", "Al Diaz"]], { count: 9, more: 5 }], ["1-2 Dagger", [["DUKE", "Sam Patel", "SL"], ["KITE", "Ivy Fox"], ["HAWK", "Jo Becker"], ["ECHO", "Tom Reed"]], { count: 8, more: 4 }], ["1-3 Saber", [["JUNO", "Mia Cruz", "SL"], ["ORCA", "Ray Wu"], ["FROST", "Eli Moss"], ["SAGE", "Bo Kim"]], { count: 10, more: 6 }]];
T(c, 40, 140, "1st Platoon “Hammer” · your platoon", { size: 16, weight: 700, color: W.fg }); T(c, 40, 164, "Leader KNOX (you) · Radio: Hammer net FRS 1, alternate FRS 2", { size: 13, color: W.muted });
sq.forEach(([n, ms, o], i) => squadCard(c, 40 + i * (pw + 16), 196, pw, n, ms, { ...o, readOnly: true }));
T(c, 40, 470, "Other units", { size: 16, weight: 700, color: W.fg });
const others = [["Command", "BARON · 3 players"], ["2nd Platoon “Anvil”", "no leader yet · 7 players · 2 squads"], ["3rd–5th Platoons", "92 players · 9 squads"]];
others.forEach(([n, s], i) => { const r = card(c, 40, 504 + i * 64, 1112, 56, { name: "collapsed: " + n }); IC(r, "chevRight", 16, 18, 20, W.muted); T(r, 46, 9, n, { size: 14.5, weight: 600, color: W.fg }); T(r, 46, 30, s, { size: 12.5, color: W.muted }); });
T(c, 40, 712, "Red Cell is hidden from Task Force Raven.", { size: 13, color: W.muted });
return b.name;
