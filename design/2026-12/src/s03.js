// @page 08 · Settings + states
// S03 Faction settings › Staff and permissions (Raven). Roles: faction leader (owner of the plan), faction staff
// (co-leaders), unit leaders (platoon, squad), player. Nobody outside Raven has a role (path A needs no promoter).
// Folds in the EventOwner role work (PRs #431/#434/#439): here the owner is the faction leader of a plan.
const b = board("S03 · Raven co-leaders and permissions — desktop 1440", 3080, 0, 1440, 1160);
pHeader(b);
const c = pSide(b, "Faction settings");
pTitle(c, "Faction settings", null);
tabsRow(c, 40, 80, ["General", "Staff", "Visibility", "Danger zone"], "Staff", { w: 1112 });
T(c, 40, 140, "Raven's leaders", { size: 17, weight: 700, color: W.fg });
wBtn(c, 1152 - 160, 132, "Add co-leader", { w: 160, icon: "userPlus" });
const cols = [["Person", 300], ["Role", 240], ["Can", 320], ["Status", 170], ["", 82]];
const M = { t: "⋯", color: W.fg, weight: 700, size: 18 };
const rows = [
  [{ t: "Chris Tan (BARON)", sub: "ctan@example.com", av: "BA", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "Faction leader (owner)", weight: 600 }, "Everything", { chip: ["Email confirmed", "ok"] }, M],
  [{ t: "Jo Park (ATLAS)", sub: "jo.park@example.com", av: "AT", avFill: FX.bluBg, avColor: FX.bluFg }, "Co-leader", "Same as the leader, except delete or transfer", { chip: ["Email confirmed", "ok"] }, M],
  [{ t: "Marcus Lee (KNOX)", sub: "m.lee@example.com", av: "KN", avFill: FX.bluBg, avColor: FX.bluFg }, "Platoon leader · 1st Plt", "View Raven; own unit's emails", { chip: ["Email confirmed", "ok"] }, M],
];
table(c, 40, 176, 1112, cols, rows, { rh: 60 });
T(c, 40, 176 + 42 + 180 + 12, "⋯ = Change role · Remove · Transfer ownership (owner only). A role reaches Tracking only for a confirmed email.", { size: 13, color: W.muted });
T(c, 40, 176 + 42 + 180 + 50, "What each role can do", { size: 17, weight: 700, color: W.fg });
const pcols = [["", 340], ["Faction leader", 190], ["Co-leader", 190], ["Platoon / squad leader", 220], ["Player", 172]];
const Y = { t: "✓", color: W.ok, weight: 700 }, N = { t: "—", color: W.muted }, Vw = (s) => ({ t: s, color: W.fg, size: 13 });
const prow = [["Recruiting, roster, change requests", Y, Y, Vw("view"), Vw("view roster")], ["Units", Y, Y, Vw("view"), Vw("view")],
  ["Briefing, map, radio, files", Y, Y, Vw("read; leaders' annex"), Vw("read")], ["Announcements", Y, Y, N, N],
  ["Send to Tracking, now or scheduled", Y, Vw("✓ own account"), N, N], ["Send update; withdraw", Y, Y, N, N],
  ["Emails and emergency contacts", Y, Y, Vw("own unit, email only"), N], ["Head count (Raven total)", Y, Y, Y, N], ["Delete the plan, transfer ownership", Y, Vw("after 72 h takeover"), N, N]];
table(c, 40, 176 + 42 + 180 + 86, 1112, pcols, prow, { rh: 40 });
const tk = card(c, 40, 176 + 42 + 180 + 86 + 42 + 9 * 40 + 20, 1112, 96, { name: "takeover" });
T(tk, 20, 16, "If BARON goes quiet", { size: 15, weight: 700, color: W.fg });
T(tk, 20, 42, "A co-leader can ask to take over Raven. BARON is emailed; with no answer in 72 hours, the co-leader becomes owner and scheduled sends move to their account. In Tracking, co-leaders can already end Raven's game.", { size: 13.5, color: W.muted, w: 1070, lh: 1.45 });
return b.name;
