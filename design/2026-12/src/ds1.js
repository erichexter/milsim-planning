// @page 01 · System
// DS1 Tokens: the BLUFOR family tokens (from Tracking apps/web styles.css + 1.0.2 kit) plus the few Planning adds.
const b = board("DS1 · Tokens (family) — 1440", 0, 0, 1440, 1240);
const c = G(b, "content", 0, 0, 1440, 1240, W.bg);
wedge(c, 60, 48, 40); T(c, 114, 48, "BLUFOR family tokens", { size: 30, weight: 800, color: W.fg });
T(c, 114, 90, "Base: Tracking web :root (bg, panel, line, fg, muted, err, ok) plus the BLUFOR kit's warn and ink. Contrast fixes (WCAG AA) apply to both products: button fill, link color, control border. Tracking web uses system-ui today; the family uses Inter.", { size: 15, color: W.muted, w: 1240 });
const sw = (x, y, hex, name, note) => { const g = G(c, "swatch: " + name, x, y, 150, 120, null); R(g, 0, 0, 150, 64, hex, { r: 10, stroke: "#3A4050" }); T(g, 0, 74, name, { size: 13.5, weight: 700, color: W.fg }); T(g, 0, 94, hex.toUpperCase() + (note ? " · " + note : ""), { size: 12, color: W.muted, font: MONO, w: 150 }); };
kicker(c, 60, 140, "Dark (the only app theme) · proposed for both products");
[["#14161B", "bg"], ["#1C1F27", "panel"], ["#2A2E39", "line"], ["#E6E9EF", "fg"], ["#8B93A5", "muted"], ["#2F6BEB", "button (4.8:1 white)"], ["#6B9BFF", "link · focus (6.1:1)"], ["#636B7E", "control border (3.1:1)"], ["#FF6B5C", "err"], ["#3ECF8E", "ok"], ["#E0A040", "warn"], ["#0F1116", "ink"]].forEach(([h, n], i) => sw(60 + (i % 8) * 166, 168 + Math.floor(i / 8) * 136, h, n));
kicker(c, 60, 450, "Brand (shared with every BLUFOR app)");
[["#C6F28A", "lime (mark)"], ["#141C12", "mark tile"]].forEach(([h, n], i) => sw(60 + i * 166, 478, h, n));
kicker(c, 412, 450, "Added by Planning (always shown with the side name)");
[["#2EC4B6", "BLUFOR · Raven (teal)"], ["#FF8A3D", "OPFOR (orange)"], ["#232733", "raised"], ["#0F2E2C", "teal chip bg"], ["#3A2312", "orange chip bg"]].forEach(([h, n], i) => sw(412 + i * 166, 478, h, n));
kicker(c, 60, 640, "Light (print only: the A4 briefing)");
Object.entries(LIGHT).filter(([k]) => !["focus"].includes(k)).forEach(([n, h], i) => sw(60 + (i % 8) * 166, 668 + Math.floor(i / 8) * 136, h, n));
kicker(c, 60, 950, "Type · Inter + JetBrains Mono (same as the BLUFOR kit)");
const ty = [["Page title", 26, 700, FONT, "Roster"], ["Section", 17, 700, FONT, "Ready to send to Tracking?"], ["Body", 14.5, 400, FONT, "Players read this on the web before the event."], ["Label", 13, 500, FONT, "Event name"], ["Kicker", 11.5, 700, FONT, "REQUIRED"], ["Data (mono)", 14, 700, MONO, "VIPER · 148.250 · K7MP-2RQX"]];
ty.forEach(([n, s, w, f, ex], i) => { const x = 60 + (i % 3) * 440, y = 984 + Math.floor(i / 3) * 110; T(c, x, y, n + " · " + s + "/" + w, { size: 12, color: W.muted, font: MONO }); T(c, x, y + 24, ex, { size: s, weight: w, color: W.fg, font: f, ls: n === "Kicker" ? 0.6 : 0 }); });
T(c, 60, 1196, "Minimum text size 12 px; text links 14 px or larger. Radius: 8 controls · 10 notes, nav · 12 cards · 14 dialogs. Spacing on a 4 px grid. Card and divider lines (#2A2E39) are decorative; control edges use the 3:1 border.", { size: 13, color: W.muted, w: 1300 });
return b.name;
