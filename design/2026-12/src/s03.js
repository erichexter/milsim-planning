// @page 08 · Settings + states
// S03 Event settings › Event staff: organizer (owner), co-organizers, faction leaders, marshals; full permission matrix
// (M19); invites go out at Publish or "Send now" (M18); row actions in one ⋯ menu (Minor 18).
// Folds in the EventOwner role work (PRs #431/#434/#439): "Organizer" = event owner.
const b = board("S03 · Event staff and permissions — desktop 1440", 3080, 0, 1440, 1160);
pHeader(b);
const c = pSide(b, "Event settings");
pTitle(c, "Event settings", null);
tabsRow(c, 40, 80, ["General", "Event staff", "Visibility", "Danger zone"], "Event staff", { w: 1112 });
T(c, 40, 140, "Event staff", { size: 17, weight: 700, color: W.fg });
wBtn(c, 1152 - 160, 132, "Add person", { w: 160, icon: "userPlus" });
const cols = [["Person", 300], ["Role", 220], ["Scope", 260], ["Status", 250], ["", 82]];
const M = { t: "⋯", color: W.fg, weight: 700, size: 18 };
const rows = [
  [{ t: "Hex", sub: "hex@example.com", av: "HX" }, { t: "Organizer (owner)", weight: 600 }, "Whole event", { chip: ["Active", "ok"] }, M],
  [{ t: "Sam Ortiz", sub: "sam.ortiz@example.com", av: "SO" }, "Co-organizer", "Whole event", { chip: ["Active", "ok"] }, M],
  [{ t: "Chris Tan (BARON)", sub: "ctan@example.com", av: "BA", avFill: FX.bluBg, avColor: FX.bluFg }, "Faction leader", { chip: ["Raven", "blu"] }, { chip: ["Active", "ok"] }, M],
  [{ t: "Riley Shaw (GHOST)", sub: "riley.s@example.com", av: "GH", avFill: FX.redBg, avColor: FX.redFg }, "Faction leader", { chip: ["Red Cell", "red"] }, { chip: ["Active", "ok"] }, M],
  [{ t: "Dee Marsh", sub: "dee.m@example.com", av: "DM" }, "Marshal", "Both sides, view only", { chip: ["Invite at Publish", "draft"] }, M],
];
table(c, 40, 176, 1112, cols, rows, { rh: 60 });
T(c, 40, 176 + 42 + 300 + 12, "⋯ = Change role · Send invite now · Remove · Transfer ownership (owner only). In BLUFOR Tracking, event staff join every side's game.", { size: 13, color: W.muted });
T(c, 40, 176 + 42 + 300 + 50, "What each role can do", { size: 17, weight: 700, color: W.fg });
const pcols = [["", 300], ["Organizer", 170], ["Faction leader", 170], ["Platoon / squad leader", 210], ["Marshal", 130], ["Player", 132]];
const Y = { t: "✓", color: W.ok, weight: 700 }, N = { t: "—", color: W.muted }, O = { t: "own side", color: W.fg, size: 13 }, Vw = (s) => ({ t: s, color: W.fg, size: 13 });
const prow = [["Edit event, sign-up, times", Y, N, N, N, N], ["Send to Tracking (first time)", Y, N, N, N, N], ["Send update to Tracking", Y, O, N, N, N],
  ["Roster, squads, change requests", Y, O, Vw("view own side"), Vw("view all"), Vw("view own side")], ["Briefing, maps, files", Y, O, Vw("read own side"), Vw("read all"), Vw("read own side")],
  ["Radio plan", Y, O, Vw("view own side"), Vw("view all"), Vw("own nets")], ["Announcements", Y, O, N, N, N], ["Game day view", Y, O, N, Y, N],
  ["Emails and emergency contacts", Y, O, Vw("own unit, email only"), Y, N]];
table(c, 40, 176 + 42 + 300 + 86, 1112, pcols, prow, { rh: 40 });
return b.name;
