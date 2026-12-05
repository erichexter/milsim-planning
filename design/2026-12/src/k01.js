// @page 09 · Path B: small-field annual event
// K01 Path B start. Persona: a small local field's owner or staffer who runs one multi-hour special event a year
// (one day, 40–150 players). "Copy last year's event" is the main start: the field map and rules are saved with the
// field; sides, briefing text and questions are copied; players are not, but last year's list can be emailed.
const b = board("K01 · Path B: small-field annual event — copy last year's event — desktop 1440", 0, 0, 1440, 900);
pHeader(b, { user: ["DM", "Dee Marsh"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 280;
T(c, X, 58, "New event at Cedar Hill Airsoft", { size: 26, weight: 700, color: W.fg });
const k = card(c, X, 110, 880, 470, { name: "copy last year", stroke: W.accent, sw: 2 });
radio(k, 24, 26, true); T(k, 56, 22, "Copy last year's event", { size: 17, weight: 700, color: W.fg }); chip(k, 56 + tw("Copy last year's event", 17, 700) + 12, 24, "Fastest", "lime");
wSelect(k, 56, 60, 560, "Cedar Hill Winter Op · Sat Jan 17, 2026 · 104 players");
wInput(k, 56, 112, "New date", { w: 270, value: "Sat, Jan 16, 2027", suffix: "calendar", req: true }); wInput(k, 342, 112, "Hours", { w: 274, value: "10:00 – 15:00 Central" });
T(k, 56, 206, "Kept", { size: 14, weight: 700, color: W.fg });
[["Field map and rules", "from the field page: AO, points, FPS limits, waiver link"], ["Two sides", "BLUFOR and OPFOR, 60 places each, you assign or auto-balance"], ["One-page briefing", "last year's text; dates updated for you"], ["Sign-up questions", "name, callsign, play-with, emergency contact"]].forEach(([t, s], i) => { const ry = 234 + i * 34;
  IC(k, "check", 56, ry + 1, 18, W.ok, 2.4); T(k, 84, ry, t, { size: 14, weight: 600, color: W.fg }); T(k, 260, ry, s, { size: 13.5, color: W.muted, w: 580 }); });
wCheck(k, 56, 386, true, "Email last year's 104 players when you publish sign-up", { w: 600 });
T(k, 56, 420, "Nothing is emailed until you publish. Players are never copied. Selling tickets on your own site? Upload its export (Excel or CSV) and buyers are added.", { size: 13, color: W.muted, w: 780, lh: 1.4 });
const t2 = G(c, "template", X, 596, 880, 64, W.panel, { r: 10, stroke: W.line });
radio(t2, 24, 22, false); T(t2, 56, 12, "Start from the template", { size: 15, weight: 600, color: W.fg }); T(t2, 56, 34, "Two sides, 5 hours, a one-page briefing, Cedar Hill's map and rules.", { size: 13, color: W.muted });
actionBar(b, 900 - 72, "Cancel", [["Create Winter Op 2027", "primary"]], { x: X });
return b.name;
