// @page 05 · Briefing, maps, comms
// B04 Briefing, print / save as PDF (light theme, A4 portrait at 96 dpi). For the paper copy at the gate; not an offline mode.
Object.assign(W, LIGHT);
const b = board("B04 · Briefing print (light, A4) — 794x1123", 3570, 0, 794, 1123, "#FFFFFF");
wedge(b, 56, 48, 28); T(b, 94, 50, "BLUFOR Planning", { size: 15, weight: 800, color: W.fg });
T(b, 794 - 56 - 260, 52, "Printed Dec 5, 2026 · version 4", { size: 11.5, color: W.muted, w: 260, align: "right" });
hr(b, 56, 92, 682);
T(b, 56, 112, EV.name, { size: 26, weight: 800, color: W.fg }); T(b, 56, 148, EV.date + " · " + EV.where, { size: 13, color: W.muted });
T(b, 56, 170, "Briefing for Task Force Raven · VIPER, 1st Plt · 1-1", { size: 13, weight: 600, color: W.fg });
let y = 214;
const h2 = (t) => { T(b, 56, y, t, { size: 17, weight: 700, color: W.fg }); y += 30; };
const p = (t, lines) => { T(b, 56, y, t, { size: 12.5, color: W.fg, w: 682, lh: 1.55 }); y += lines * 20 + 14; };
h2("Situation"); p("Red Cell has held the town of Kestrel for two weeks and runs patrols on the ridge road at night. Task Force Raven arrives Saturday morning at its staging area.", 2);
h2("Raven: mission"); p("Hold Kestrel Ridge (OBJ HAMMER) from game start, Saturday 09:00, until ENDEX Sunday 13:00. Deny the enemy use of the ridge road. Each radio relay held at the top of the hour: 1 point. OBJ HAMMER held at ENDEX: 10 points. Marshals decide ties.", 3);
h2("Schedule");
[["Sat 06:30", "Gate opens, chrono"], ["Sat 08:30", "Safety brief (all)"], ["Sat 09:00", "Game starts"], ["Sat 19:00", "Night op until 23:00"], ["Sun 13:00", "Game ends (ENDEX)"]].forEach(([t, e]) => { T(b, 56, y, t, { size: 12.5, weight: 600, color: W.fg, font: MONO }); T(b, 160, y, e, { size: 12.5, color: W.fg }); y += 22; }); y += 14;
h2("Raven: comms plan");
R(b, 56, y, 682, 28, LIGHT.ink); ["Net", "Lead", "Channel", "MHz", "Alternate"].forEach((h, k) => T(b, 66 + [0, 170, 260, 370, 470][k], y + 7, h.toUpperCase(), { size: 10.5, weight: 700, color: W.muted, ls: 0.5 })); y += 28;
NETS_RAVEN.forEach(r => { r.forEach((v, k) => T(b, 66 + [0, 170, 260, 370, 470][k], y + 7, v, { size: 12, color: W.fg, font: k === 3 ? MONO : FONT })); hr(b, 56, y + 29, 682); y += 30; });
T(b, 56, y + 8, "GMRS 20 needs a GMRS license (one per family). FRS and MURS need no license.", { size: 11.5, color: W.muted }); y += 40;
h2("Your unit"); p("1st Platoon “Hammer” (KNOX) › 1-1 Viper. Squad leader: VIPER (you). 9 players.", 1);
hr(b, 56, 1123 - 64, 682); T(b, 56, 1123 - 50, PLAN_URL + "/e/kestrel-ridge/briefing · page 1 of 1", { size: 11, color: W.muted });
T(b, 794 - 56 - 330, 1123 - 50, "In the field: BLUFOR Tracking › Event briefing, without signal.", { size: 11, color: W.muted, w: 330, align: "right" });
return b.name;
