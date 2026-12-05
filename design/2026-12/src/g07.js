// @page 07 · Go live (handoff to Tracking)
// G07 BLUFOR Tracking web (Command), event Overview: the "Planned in BLUFOR Planning" banner and which parts are owned by Planning.
const b = board("G07 · Tracking web: planned in BLUFOR Planning — desktop 1440", 3080, 1160, 1440, 900);
pHeader(b, { product: "Tracking", nav: "Events" });
const sh = G(b, "event subhead (Tracking)", 0, 56, 1440, 60, W.panel); hr(sh, 0, 59, 1440);
const bk = G(sh, "back", 24, 14, 34, 32, null, { r: 8, stroke: W.line }); IC(bk, "chevLeft", 7, 6, 20, W.fg);
T(sh, 72, 9, "OP: KESTREL RIDGE · Raven", { size: 16, weight: 700, color: W.fg }); T(sh, 72, 32, "12/12/2026 · Kestrel Ranch, Dripping Springs, Texas", { size: 13, color: W.muted });
const stt = G(sh, "status", 1440 - 130, 18, 106, 24, null, { r: 12, stroke: W.accent }); TC(stt, 0, 0, 24, "SCHEDULED", { size: 11, weight: 700, color: W.accent, w: 106, align: "center", ls: 0.6 });
const tb = G(b, "tabs (Tracking)", 0, 116, 1440, 46, W.bg); hr(tb, 0, 45, 1440);
let tx = 24; for (const t of ["Overview", "Roster", "Map", "Live", "Reports", "Log", "TAK"]) { const on = t === "Overview"; TC(tb, tx + 12, 0, 46, t, { size: 15, weight: 600, color: on ? W.fg : W.muted }); if (on) R(tb, tx, 43, t.length * 9 + 24, 2, W.accent); tx += t.length * 9 + 40; }
const c = G(b, "content", 0, 162, 1440, 738, W.bg);
const pb = G(c, "planned in Planning banner", 24, 24, 1392, 72, "#1A2614", { r: 10, stroke: "#36502A" });
wedge(pb, 16, 16, 40); T(pb, 70, 14, "Planned in BLUFOR Planning", { size: 15.5, weight: 700, color: W.fg });
T(pb, 70, 38, "Roster, units, briefing and the event map came from Planning (last update today 10:42). Edit them there, then Send update.", { size: 13.5, color: W.fg, w: 1000 });
wBtn(pb, 1392 - 16 - 190, 17, "Open in Planning", { kind: "ghost", w: 190, icon: "ext" });
const own = card(c, 24, 116, 680, 320, { name: "who owns what" });
T(own, 20, 18, "Where to change what", { size: 16, weight: 700, color: W.fg });
[["Roster, squads, roles", "Planning", "lime"], ["Briefing (pinned orders)", "Planning", "lime"], ["AO boundary, base layer, points", "Planning (map editor is shared)", "lime"], ["Sessions: start, pause, next", "Tracking", "open"], ["Live orders, reports, TAK", "Tracking", "open"], ["Join codes and gate QR", "Tracking", "open"]].forEach(([t, w2, k], i) => { const ry = 56 + i * 42;
  T(own, 20, ry, t, { size: 14, color: W.fg }); chip(own, 420, ry - 2, w2, k); if (i < 5) hr(own, 20, ry + 30, 640); });
const ov = card(c, 720, 116, 696, 320, { name: "overview" });
T(ov, 20, 18, "Game", { size: 16, weight: 700, color: W.fg });
[["Faction", "Task Force Raven (Red Cell has its own game)"], ["Players", "164 on the roster · 132 joined"], ["Units", "3 platoons · 10 squads"], ["Orders", "5 pinned (from the briefing)"], ["Map", "AO 2.4 km² · drone survey zoom 13–19"]].forEach(([l, v], i) => { const ry = 56 + i * 44; T(ov, 20, ry, l, { size: 14, color: W.muted }); T(ov, 160, ry, v, { size: 14, color: W.fg }); });
note(c, 24, 456, 1392, "Roster edits in Tracking (for example a leader moving a player in the field) are kept in Tracking and shown in Planning as “changed in Tracking”; Planning never overwrites them without asking (open question: confirm this rule).", "warn");
return b.name;
