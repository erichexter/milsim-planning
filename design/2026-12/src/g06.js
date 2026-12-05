// @page 07 · Go live (handoff to Tracking)
// G06 Send update to Tracking: after go-live, changes are listed and sent on purpose, with what players will see.
const b = board("G06 · Send update to Tracking (after go-live) — desktop 1440", 1540, 1160, 1440, 900);
pHeader(b);
const c = pSide(b, "Go live", { status: "Live in Tracking", statusKind: "live" });
pTitle(c, "Live in BLUFOR Tracking", null);
const m = wModal(b, 720, 620, "Send 5 changes to Tracking");
T(m, 24, 58, "Players see these in Tracking within a minute when they have signal; others get them when they reconnect.", { size: 14, color: W.muted, w: 672, lh: 1.45 });
const ch = [["users", "WREN moved 1-1 Viper → 1-2 Dagger", "Approved change request · WREN and both squad leaders are told", true], ["users", "RANGER placed in 1-2 Dagger", "Was unassigned", true], ["users", "MOOSE placed in Red Cell 2-1", "Was unassigned", true], ["book", "Briefing › Schedule edited", "Gate 06:30 (was 07:00) · updates the pinned order", true], ["pin", "New point: Water point", "Admin type, near FOB North", false]];
ch.forEach(([ic, t, s, on], i) => { const ry = 116 + i * 70; R(m, 24, ry + 10, 20, 20, on ? W.accent : W.panel, { r: 5, stroke: on ? null : PH, sw: 1.5 }); if (on) IC(m, "check", 26, ry + 12, 16, "#FFFFFF", 3); IC(m, ic, 62, ry + 10, 20, W.muted); T(m, 96, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 590 }); T(m, 96, ry + 22, s, { size: 13, color: W.muted, w: 590 }); if (i < 4) hr(m, 96, ry + 56, 600); });
T(m, 24, 476, "Unticked changes stay here for the next update.", { size: 13, color: W.muted });
wBtn(m, 720 - 24 - 170, 620 - 64, "Send 4 changes", { w: 170, icon: "send" }); wBtn(m, 720 - 24 - 170 - 12 - 100, 620 - 64, "Cancel", { kind: "ghost", w: 100 });
return b.name;
