// @page 08 · Settings + states
// S03 Event settings › Team and permissions: co-organizers, faction leaders, marshals; what each role may do.
// Folds in the EventOwner role work (PRs #431/#434/#439): "Organizer" here = event owner.
const b = board("S03 · Event team and permissions — desktop 1440", 3080, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Event settings");
pTitle(c, "Event settings", null);
tabsRow(c, 40, 80, ["General", "Team and permissions", "Visibility", "Field limits", "Danger zone"], "Team and permissions", { w: 1112 });
T(c, 40, 140, "People who run this event", { size: 17, weight: 700, color: W.fg });
wBtn(c, 1152 - 160, 132, "Add person", { w: 160, icon: "userPlus" });
const cols = [["Person", 300], ["Role", 220], ["Scope", 260], ["Status", 160], ["", 172]];
const rows = [
  [{ t: "Hex", sub: "hex@example.com", av: "HX" }, { t: "Organizer (owner)", weight: 600 }, "Whole event", { chip: ["Active", "ok"] }, { t: "Transfer ownership", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Sam Ortiz", sub: "sam.ortiz@example.com", av: "SO" }, "Co-organizer", "Whole event", { chip: ["Active", "ok"] }, { t: "Change · Remove", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Chris Tan (BARON)", sub: "ctan@example.com", av: "BA", avFill: FX.bluBg, avColor: FX.bluFg }, "Faction leader", { t: "Task Force Raven", color: FX.bluFg }, { chip: ["Active", "ok"] }, { t: "Change · Remove", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Riley Shaw (GHOST)", sub: "riley.s@example.com", av: "GH", avFill: FX.redBg, avColor: FX.redFg }, "Faction leader", { t: "Red Cell", color: FX.redFg }, { chip: ["Active", "ok"] }, { t: "Change · Remove", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Dee Marsh", sub: "dee.m@example.com", av: "DM" }, "Marshal", "Both factions, read-only", { chip: ["Invited", "open"] }, { t: "Resend · Remove", color: W.accent, weight: 600, size: 13.5 }],
];
table(c, 40, 176, 1112, cols, rows, { rh: 60 });
T(c, 40, 176 + 42 + 300 + 28, "What each role can do", { size: 17, weight: 700, color: W.fg });
const pcols = [["", 300], ["Organizer", 170], ["Faction leader", 170], ["Platoon / squad leader", 210], ["Marshal", 130], ["Player", 132]];
const Y = { t: "✓", color: W.ok, weight: 700 }, N = { t: "—", color: W.muted }, O = { t: "own faction", color: W.fg, size: 13 };
const prow = [["Edit event, sign-up, go live", Y, N, N, N, N], ["Roster, squads, approve requests", Y, O, N, N, N], ["Briefing and maps", Y, O, N, N, N], ["Radio plan", Y, O, { t: "view all", color: W.fg, size: 13 }, { t: "view", color: W.fg, size: 13 }, { t: "own nets", color: W.fg, size: 13 }], ["See emails and emergency contacts", Y, O, { t: "own unit", color: W.fg, size: 13 }, Y, N]];
table(c, 40, 176 + 42 + 300 + 64, 1112, pcols, prow, { rh: 44 });
return b.name;
