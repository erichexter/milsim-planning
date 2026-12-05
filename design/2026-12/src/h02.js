// @page 04 · Faction workspace
// H02 Units on a phone: no drag and drop; tap a player, then pick the squad in a sheet.
const b = board("H02 · Move a player (tap, not drag) — mobile 390", 1540, 2400, 390, 844);
let y = mHeader(b, { back: true, title: "Units", sub: "Task Force Raven" });
const c = G(b, "content (dimmed)", 0, y, 390, b.height - y, W.bg);
squadCard(c, 16, 16, 358, "1-1 Viper", [["VIPER", "Dana Ruiz", "SL"], ["SHADE", "Ed Cole"]], { count: 9, more: 7, readOnly: true });
R(b, 0, 0, 390, 844, "#05070A", { op: 0.62, name: "sheet backdrop" });
const s = G(b, "sheet: move RANGER", 0, 330, 390, 514, W.panel, { r: 0 });
s.borderRadiusTopLeft = 18; s.borderRadiusTopRight = 18; s.borderRadiusBottomLeft = 0; s.borderRadiusBottomRight = 0;
R(s, 177, 8, 36, 5, "#4A5060", { r: 3, name: "grabber" });
T(s, 20, 28, "Move RANGER", { size: 18, weight: 700, color: W.fg }); T(s, 20, 54, "Alex Moreno · not assigned · no team", { size: 13, color: W.muted });
kicker(s, 20, 88, "1st Platoon “Hammer”");
const opts = [["1-1 Viper", "9/10", false], ["1-2 Dagger", "8/10 · 4 from Bravo-6", true], ["1-3 Saber", "10/10 · full", false]];
opts.forEach(([n, sub, on], i) => { const r = G(s, "option: " + n, 12, 110 + i * 56, 366, 52, on ? "#18213A" : null, { r: 10, stroke: on ? W.accent : null });
  radio(r, 12, 16, on); T(r, 44, 8, n, { size: 15, weight: 600, color: sub.includes("full") ? W.muted : W.fg }); T(r, 44, 29, sub, { size: 12.5, color: sub.includes("full") ? W.warn : W.muted }); });
const p2 = G(s, "platoon: 2nd (collapsed, tap to open)", 16, 284, 358, 44, W.ink, { r: 10, stroke: W.line }); TC(p2, 14, 0, 44, "2nd Platoon “Anvil” · 2 squads, 10 places", { size: 13.5, color: W.fg, w: 300 }); IC(p2, "chevDown", 326, 13, 18, W.muted);
wBtn(s, 16, 352, "Move to 1-2 Dagger", { w: 358, h: 48 });
wBtn(s, 16, 410, "Cancel", { w: 358, h: 44, kind: "ghost" });
R(s, 127, 500, 134, 5, "#FFFFFF", { r: 3, name: "home indicator" });
return b.name;
