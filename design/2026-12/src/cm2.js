// @page 05 · Briefing, maps, comms
// CM2 Radio (faction leader view). Legal channel lists by region (M17, Q14): US FRS/GMRS/MURS by default, EU PMR446;
// licensed bands only by opt-in. Path A: Raven plans only Raven; channels the event uses (its marshal net, typed in by the leader)
// are shown and avoided. Export as CHIRP CSV and a printable card (Minor 22).
// Folds in issues #897–#904 and PRs #926/#951 (channels, primary/alternate, conflicts, validation, export, audit log).
const b = board("CM2 · Radio (Raven nets, channels, conflicts) — desktop 1440", 1540, 2400, 1440, 1000);
pHeader(b);
const c = pSide(b, "Radio");
pTitle(c, "Radio", null);
T(c, 40, 72, "Raven's nets. Players see their own nets; Raven leaders see all of Raven's.", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 140, 30, "Add net", { w: 140, icon: "plus" });
wBtn(c, 1152 - 140 - 12 - 150, 30, "Print card", { kind: "ghost", w: 150, icon: "file" });
wBtn(c, 1152 - 140 - 24 - 150 - 170, 30, "CHIRP CSV", { kind: "ghost", w: 170, icon: "download" });
const rg = G(c, "region", 40, 112, 760, 40, null);
T(rg, 0, 10, "Region: United States · FRS, GMRS (license needed), MURS · event marshals: MURS 1", { size: 13.5, color: W.fg, w: 640 }); rlink(rg, 760, 10, "Change region");
const cf = G(c, "conflict banner", 40, 160, 760, 52, "#2E1A1A", { r: 10, stroke: "#7A2E2A" });
IC(cf, "warn", 14, 16, 20, W.err); T(cf, 46, 8, "1 conflict: FRS 3 (462.6125) is used by Anvil and Spear", { size: 14, weight: 700, color: W.fg, w: 690 }); T(cf, 46, 28, "Two Raven platoons would talk over each other. Move one of them.", { size: 13, color: W.muted, w: 690 });
const cols = [["Net", 170], ["Unit", 210], ["Primary", 130], ["Alternate", 130], ["Check", 120]];
const S = (n, k) => ({ chip: [n, k] });
const rows = [
  [{ t: "Command", weight: 600 }, "Raven command", { t: "GMRS 20", mono: true }, { t: "GMRS 18", mono: true }, { chip: ["License", "warn"] }],
  [{ t: "Hammer", weight: 600 }, "1st Platoon", { t: "FRS 1", mono: true }, { t: "FRS 2", mono: true }, { chip: ["OK", "ok"] }],
  [{ t: "Viper", weight: 600 }, "Squad 1-1", { t: "FRS 8", mono: true }, { t: "—", color: W.muted }, { chip: ["OK", "ok"] }],
  [{ t: "Anvil", weight: 600 }, "2nd Platoon", { t: "FRS 3", mono: true, color: W.err, weight: 700 }, { t: "FRS 4", mono: true }, { chip: ["Conflict", "err"] }],
  [{ t: "Spear", weight: 600 }, "5th Platoon", { t: "FRS 3", mono: true, color: W.err, weight: 700 }, { t: "FRS 6", mono: true }, { chip: ["Conflict", "err"] }],
  [{ t: "Marshals", weight: 600, color: W.muted }, { t: "The event (avoid)", color: W.muted }, { t: "MURS 1", mono: true, color: W.muted }, { t: "—", color: W.muted }, { chip: ["Reserved", "muted"] }],
];
table(c, 40, 228, 760, cols, rows, { rh: 52, hl: [3, 4] });
T(c, 40, 228 + 42 + 6 * 52 + 14, "GMRS needs a license (one per family, covers the whole family). FRS 8–14 are low power. MURS needs no license. Licensed bands such as amateur 2 m are off; turning them on warns that every operator needs a license.", { size: 13, color: W.muted, w: 760, lh: 1.5 });
T(c, 40, 228 + 42 + 6 * 52 + 62, "FRS channels need Part 95 FRS-certified radios. A radio programmed from a CHIRP file is not one.", { size: 12.5, color: W.warn, w: 760 });
const al = card(c, 816, 114, 336, 760, { name: "change log" });
T(al, 20, 18, "Change log", { size: 16, weight: 700, color: W.fg }); rlink(al, 316, 19, "Export CSV", { size: 14 });
filterBtn(al, 20, 52, "All nets", { w: 140 }); filterBtn(al, 168, 52, "Last 30 days", { w: 148 });
T(al, 20, 100, "Co-leaders only.", { size: 12.5, color: W.muted, w: 296 });
const log = [["Dec 4, 21:10", "ATLAS", "Spear primary FRS 5 → FRS 3"], ["Dec 4, 20:55", "BARON", "Anvil primary set FRS 3"], ["Dec 3, 18:32", "BARON", "Marked MURS 1 as the event's marshal net"], ["Dec 2, 09:15", "KNOX", "Hammer alternate FRS 7 → FRS 2"], ["Nov 30, 16:38", "BARON", "Command, Hammer, Anvil copied from your plan for OP: IRON RIDGE"]];
log.forEach(([t, who, what], i) => { const ry = 136 + i * 84; T(al, 20, ry, t + " · " + who, { size: 12.5, color: W.muted, font: MONO }); T(al, 20, ry + 22, what, { size: 13.5, color: W.fg, w: 296, lh: 1.4 }); if (i < log.length - 1) hr(al, 20, ry + 72, 296); });
return b.name;
