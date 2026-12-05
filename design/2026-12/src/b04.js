// @page 05 · Briefing, maps, comms
// B04 Briefing, print / save as PDF (light theme, A4 portrait at 96 dpi). For the paper copy at the gate; not an offline mode.
Object.assign(W, LIGHT);
const b = board("B04 · Briefing print (light, A4) — 794x1123", 3570, 0, 794, 1123, "#FFFFFF");
wedge(b, 56, 48, 28); T(b, 94, 50, "BLUFOR Planning", { size: 15, weight: 800, color: W.fg });
T(b, 794 - 56 - 260, 52, "Printed Dec 5, 2026 · version 4", { size: 11.5, color: W.muted, w: 260, align: "right" });
hr(b, 56, 92, 682);
T(b, 56, 112, EV.name, { size: 26, weight: 800, color: W.fg }); T(b, 56, 148, EV.date + " · " + EV.where, { size: 13, color: W.muted });
T(b, 56, 170, "Briefing for Task Force Raven (BLUFOR) · VIPER, 1st Plt · 1-1", { size: 13, weight: 600, color: W.fg });
let y = 214;
const h2 = (t) => { T(b, 56, y, t, { size: 17, weight: 700, color: W.fg }); y += 30; };
const p = (t, lines) => { T(b, 56, y, t, { size: 12.5, color: W.fg, w: 682, lh: 1.55 }); y += lines * 20 + 14; };
h2("Situation"); p("Red Cell has held the town of Kestrel for two weeks and runs patrols on the ridge road at night. Task Force Raven arrives Saturday 08:00 at FOB North.", 2);
h2("Mission"); p("Hold Kestrel Ridge (OBJ HAMMER) from 09:00 Saturday until ENDEX Sunday 13:00. Deny Red Cell use of the ridge road. Each relay held at the top of the hour: 1 point. OBJ held at ENDEX: 10 points. Marshals decide ties.", 3);
h2("Schedule");
[["Sat 07:00", "Gate opens, chrono"], ["Sat 08:30", "Safety brief (all)"], ["Sat 09:00", "Game on"], ["Sat 19:00", "Night op until 23:00"], ["Sun 13:00", "ENDEX"]].forEach(([t, e]) => { T(b, 56, y, t, { size: 12.5, weight: 600, color: W.fg, font: MONO }); T(b, 160, y, e, { size: 12.5, color: W.fg }); y += 22; }); y += 14;
h2("Comms plan");
const rows = [["Command net", "BARON", "148.000", "148.500"], ["Hammer (1st Plt)", "KNOX", "148.250", "148.750"], ["Anvil (2nd Plt)", "—", "149.000", "149.500"], ["Medic / marshal", "—", "151.625", "—"]];
R(b, 56, y, 682, 28, LIGHT.ink); ["Net", "Lead", "Primary", "Alternate"].forEach((h, i) => T(b, 66 + [0, 220, 380, 530][i], y + 7, h.toUpperCase(), { size: 10.5, weight: 700, color: W.muted, ls: 0.5 })); y += 28;
rows.forEach(r => { r.forEach((v, i) => T(b, 66 + [0, 220, 380, 530][i], y + 7, v, { size: 12.5, color: W.fg, font: i >= 2 ? MONO : FONT })); hr(b, 56, y + 29, 682); y += 30; }); y += 20;
h2("Your unit"); p("1st Platoon “Hammer” (KNOX) › 1-1 Viper. Squad leader: VIPER (you). 9 players.", 1);
hr(b, 56, 1123 - 64, 682); T(b, 56, 1123 - 50, PLAN_URL + "/e/kestrel-ridge/briefing · page 1 of 2", { size: 11, color: W.muted });
T(b, 794 - 56 - 330, 1123 - 50, "In the field, use BLUFOR Tracking: it works without signal.", { size: 11, color: W.muted, w: 330, align: "right" });
return b.name;
