// @page 06 · Players
// P07 Player profile + loadout: shared BLUFOR profile (callsign, team) and a per-event loadout declaration checked at chrono.
const b = board("P07 · Profile and loadout — desktop 1440", 5040, 0, 1440, 1000);
pHeader(b, { user: ["VR", "VIPER"] });
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 160;
T(c, X, 32, "Profile", { size: 28, weight: 700, color: W.fg });
T(c, X, 74, "Your BLUFOR profile is the same in Planning and Tracking. Organizers see it for events you sign up for.", { size: 14.5, color: W.muted });
const p = card(c, X, 116, 460, 520, { name: "profile" });
ini(p, 24, 24, "VR", 64); T(p, 104, 32, "Dana Ruiz", { size: 20, weight: 700, color: W.fg }); T(p, 104, 60, "dana.ruiz@example.com", { size: 13.5, color: W.muted });
const f = flow(116, 16);
f(wInput(p, 24, f.y, "Default callsign", { w: 412, value: "VIPER", mono: true, hint: "Used when you sign up; you can change it per event." }));
f(wInput(p, 24, f.y, "Team or club", { w: 412, value: "Bravo-6" }));
f(wInput(p, 24, f.y, "Emergency contact", { w: 412, value: "Luis Ruiz · (512) 555-0143", hint: "Only organizers of events you join see this." }));
wBtn(p, 24, f.y + 6, "Save profile", { w: 150 });
const l = card(c, X + 476, 116, 644, 760, { name: "loadout for OP: KESTREL RIDGE" });
T(l, 24, 22, "Loadout · OP: KESTREL RIDGE", { size: 18, weight: 700, color: W.fg }); chip(l, 644 - 24 - 110, 24, "Declared", "ok", { w: 100 });
T(l, 24, 52, "The field limits for this event are below. Marshals check this at chrono.", { size: 13.5, color: W.muted, w: 596 });
wLabel(l, 24, 92, "Role"); 
let rx = 24; [["Rifleman", true], ["DMR", false], ["Support gunner", false], ["Medic", false], ["Sniper", false]].forEach(([t, on]) => { const w = tw(t, 13.5, 600) + 30; const g = G(l, "role: " + t, rx, 114, w, 34, on ? "#18213A" : W.panel, { r: 17, stroke: on ? W.accent : W.line }); TC(g, 0, 0, 34, t, { size: 13.5, weight: 600, color: on ? "#7FA6FF" : W.fg, w, align: "center" }); rx += w + 8; });
wInput(l, 24, 168, "Primary replica", { w: 300, value: "M4 AEG (VFC)" }); wInput(l, 340, 168, "Chrono (FPS with 0.20 g)", { w: 280, value: "380", mono: true, hint: "Limit for Rifleman: 400 FPS." });
wInput(l, 24, 262, "Secondary", { w: 300, value: "Glock 17 GBB" }); wInput(l, 340, 262, "Chrono (FPS with 0.20 g)", { w: 280, value: "310", mono: true });
wInput(l, 24, 344, "Radio", { w: 300, value: "Baofeng UV-5R", hint: "Can you set 148–152 MHz? The radio plan uses these." }); wInput(l, 340, 344, "Eye protection", { w: 280, value: "Full-seal goggles, ANSI Z87.1+" });
const lim = G(l, "field limits", 24, 450, 596, 176, W.ink, { r: 10, stroke: W.line });
kicker(lim, 16, 14, "Field limits for this event");
[["Rifleman", "400 FPS", "—"], ["DMR", "450 FPS", "30 m min. distance, semi only"], ["Support gunner", "400 FPS", "box mag allowed"], ["Sniper", "500 FPS", "50 m min. distance, bolt only"]].forEach(([r, f2, n], i) => { const ry = 40 + i * 32; T(lim, 16, ry, r, { size: 13.5, color: W.fg }); T(lim, 170, ry, f2, { size: 13.5, weight: 600, color: W.fg, font: MONO }); T(lim, 280, ry, n, { size: 13, color: W.muted }); });
wBtn(l, 24, 650, "Save loadout", { w: 160 }); T(l, 200, 660, "Saved Dec 2 · you can change it until the gate opens.", { size: 13, color: W.muted });
return b.name;
