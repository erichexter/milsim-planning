// @page 07 · Send to Tracking (handoff)
// G06 Send update to Tracking (M4): conflicts with field moves, changes Tracking cannot take yet (greyed, with reason),
// Event briefing edits, map changes that need a new download. BARON or Raven staff send Raven's own changes.
const b = board("G06 · Send update to Raven's game — desktop 1440", 1540, 1300, 1440, 1100);
pHeader(b);
const c = pSide(b, "Go live", { status: "In Tracking · Sat 09:00", statusKind: "ready", sent: true });
pTitle(c, "Raven in BLUFOR Tracking", null);
const m = wModal(b, 760, 900, "Send changes to Raven's game");
T(m, 24, 58, "Apps pick these up the next time they check in. One leader sends at a time.", { size: 14, color: W.muted, w: 712 });
const row = (y, ic, t, s, o = {}) => { if (!o.off) { R(m, 24, y + 10, 20, 20, o.on ? W.accent : W.panel, { r: 5, stroke: o.on ? null : CTRL, sw: 1.5 }); if (o.on) IC(m, "check", 26, y + 12, 16, "#FFFFFF", 3); }
  IC(m, ic, 62, y + 10, 20, o.off ? "#4A5060" : W.muted); T(m, 96, y, t, { size: 14.5, weight: 600, color: o.off ? W.muted : W.fg, w: 630 }); T(m, 96, y + 22, s, { size: 13, color: o.sc || W.muted, w: 630, lh: 1.4 }); };
row(96, "users", "WREN: 1-1 Viper → 1-2 Dagger (Raven)", "Approved change request. WREN, VIPER and DUKE get a message.", { on: true });
const cf = G(m, "conflict", 24, 150, 712, 96, "#2B2414", { r: 8, stroke: "#5A4520" });
IC(cf, "warn", 12, 12, 18, W.warn); T(cf, 40, 10, "RANGER: you put him in 1-2 Dagger; KNOX moved him to 1-3 Saber in Tracking at 07:40", { size: 14, weight: 600, color: W.fg, w: 660 });
T(cf, 40, 34, "Field moves win until you choose.", { size: 13, color: W.muted });
wBtn(cf, 40, 56, "Keep Tracking (1-3)", { sm: true, w: 170, h: 30 }); wBtn(cf, 222, 56, "Use Planning (1-2)", { sm: true, kind: "ghost", w: 170, h: 30 });
row(262, "map", "AO edge moved 80 m north", "You redrew it from the event's new field map. Raven's game gets the new boundary.", { on: true });
row(328, "book", "Event briefing › Schedule edited", "Gate 06:30 (was 07:00). Replaces the Event briefing version; it is not an order.", { on: true });
newWork(m, 96, 376);
row(406, "pin", "New point: Water point (everyone on Raven)", "Map changed: players are told to download the event map again.", { on: true, sc: W.warn });
row(470, "edit", "Unit renamed: 2-2 Arrow → 2-2 Lance II", "Tracking cannot rename a unit yet. Stays in Planning.", { off: true });
row(530, "shield", "LYNX: Player → Squad leader", "We read Raven's roster in Tracking first and resend LYNX with his current unit and callsign, so only the role changes.", { on: true });
row(600, "clock", "Start moved: Sat Dec 12 → Sat Dec 19, 09:00", "Raven's game is rescheduled; its walk-up code moves with it. We offer an announcement draft.", { on: true });
row(666, "users", "BISHOP removed: can't come", "Removed from Raven's game (revoked). He can be added back by a leader.", { on: true });
T(m, 24, 736, "Only Raven's game changes. Unticked changes wait for the next update.", { size: 13, color: W.muted, w: 712 });
wBtn(m, 760 - 24 - 190, 900 - 64, "Send 7 changes", { w: 190, icon: "send" }); wBtn(m, 760 - 24 - 190 - 12 - 100, 900 - 64, "Cancel", { kind: "ghost", w: 100 });
return b.name;
