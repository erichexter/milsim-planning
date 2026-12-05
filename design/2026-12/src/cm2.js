// @page 05 · Briefing, maps, comms
// CM2 Radio plan: channels per unit with primary/alternate frequency, conflict and band checks, JSON export, audit log.
// Folds in GitHub issues #897–#904 (radio channel frequency management) and PRs #926/#951.
const b = board("CM2 · Radio plan (conflicts, export, audit log) — desktop 1440", 1540, 2400, 1440, 1000);
pHeader(b);
const c = pSide(b, "Radio plan");
pTitle(c, "Radio plan", null);
T(c, 40, 72, "Nets and frequencies for each unit. Players see their own net on their assignment page; leaders see all.", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 140, 30, "Add net", { w: 140, icon: "plus" }); wBtn(c, 1152 - 140 - 12 - 150, 30, "Export JSON", { kind: "ghost", w: 150, icon: "download" });
const cf = G(c, "conflict banner", 40, 114, 760, 52, "#2E1A1A", { r: 10, stroke: "#7A2E2A" });
IC(cf, "warn", 14, 16, 20, W.err); T(cf, 46, 8, "1 conflict: 149.000 MHz is used by Anvil (2nd Plt) and Red Cell HQ", { size: 14, weight: 700, color: W.fg }); T(cf, 46, 28, "Both sides will hear each other. Change one of them.", { size: 13, color: W.muted });
rlink(cf, 744, 16, "Show", { size: 13.5 });
const cols = [["Net", 190], ["Unit", 170], ["Primary MHz", 130], ["Alternate MHz", 140], ["Check", 130]];
const rows = [
  [{ t: "Command", weight: 600 }, "Raven command", { t: "148.000", mono: true }, { t: "148.500", mono: true }, { chip: ["OK", "ok"] }],
  [{ t: "Hammer", weight: 600 }, "1st Platoon", { t: "148.250", mono: true }, { t: "148.750", mono: true }, { chip: ["OK", "ok"] }],
  [{ t: "Anvil", weight: 600 }, "2nd Platoon", { t: "149.000", mono: true, color: W.err, weight: 700 }, { t: "149.500", mono: true }, { chip: ["Conflict", "err"] }],
  [{ t: "Viper", weight: 600 }, "Squad 1-1", { t: "148.300", mono: true }, { t: "—", color: W.muted }, { chip: ["OK", "ok"] }],
  [{ t: "Red HQ", weight: 600 }, { t: "Red Cell command", color: FX.redFg }, { t: "149.000", mono: true, color: W.err, weight: 700 }, { t: "150.000", mono: true }, { chip: ["Conflict", "err"] }],
  [{ t: "Medic", weight: 600 }, "Marshals + medics", { t: "151.625", mono: true }, { t: "—", color: W.muted }, { chip: ["OK", "ok"] }],
  [{ t: "Spare", weight: 600 }, "—", { t: "182.400", mono: true, color: W.warn }, { t: "—", color: W.muted }, { chip: ["Out of band", "warn"] }],
];
table(c, 40, 182, 760, cols, rows, { rh: 52, hl: [2, 4] });
T(c, 40, 182 + 42 + 7 * 52 + 14, "Band check uses the bands you allow in Event settings (now 136–174 MHz VHF). Click a frequency to edit it.", { size: 13, color: W.muted, w: 760 });
// audit log
const al = card(c, 816, 114, 336, 760, { name: "audit log" });
T(al, 20, 18, "Change log", { size: 16, weight: 700, color: W.fg }); rlink(al, 316, 19, "Export CSV", { size: 13 });
filterBtn(al, 20, 52, "All nets", { w: 140 }); filterBtn(al, 168, 52, "Last 30 days", { w: 148 });
const log = [["Dec 4, 21:10", "Hex", "Anvil primary 148.900 → 149.000"], ["Dec 4, 21:08", "R. Shaw", "Red HQ primary set 149.000"], ["Dec 3, 18:32", "Hex", "Spare added 182.400"], ["Dec 2, 09:15", "KNOX", "Hammer alternate 148.700 → 148.750"], ["Nov 30, 16:40", "Hex", "Viper net added 148.300"], ["Nov 30, 16:38", "Hex", "Command, Hammer, Anvil copied from OP: IRON RIDGE"]];
log.forEach(([t, who, what], i) => { const ry = 108 + i * 84; T(al, 20, ry, t + " · " + who, { size: 12.5, color: W.muted, font: MONO }); T(al, 20, ry + 22, what, { size: 13.5, color: W.fg, w: 296, lh: 1.4 }); if (i < log.length - 1) hr(al, 20, ry + 72, 296); });
return b.name;
