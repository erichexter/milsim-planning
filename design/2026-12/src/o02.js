// @page 03 · Organizer home + create event
// O02 My events, first run (signed in, no events): one clear start, templates, and a pointer to Tracking.
const b = board("O02 · My events, first run (empty) — desktop 1440", 1540, 0, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 260, Wd = 920;
T(c, X, 60, "Plan your first event", { size: 30, weight: 800, color: W.fg });
T(c, X, 106, "Build the roster, factions, briefing and maps here. Then send the event to BLUFOR Tracking and play it there with the same account.", { size: 16, color: W.muted, w: 760, lh: 1.5 });
const tpl = [["Blank event", "Start from nothing.", "plus"], ["Weekend milsim", "2 factions · 3 platoons each · briefing outline · comms plan.", "flag"], ["Skirmish day", "1 day, 2 sides, no platoons, short briefing.", "clock"]];
tpl.forEach(([t, s, ic], i) => { const k = card(c, X + i * 316, 186, 300, 196, { name: "template: " + t, stroke: i === 1 ? W.accent : W.line, sw: i === 1 ? 2 : 1 });
  iconTile(k, 20, 20, ic, i === 1 ? W.accent : W.muted, i === 1 ? "#18213A" : W.ink, 44); T(k, 20, 82, t, { size: 17, weight: 700, color: W.fg }); T(k, 20, 112, s, { size: 13.5, color: W.muted, w: 260, lh: 1.45 });
  if (i === 1) chip(k, 300 - 20 - 110, 30, "Popular", "lime", { w: 90 }); });
wBtn(c, X, 410, "Create event from Weekend milsim", { w: 320 });
hr(c, X, 494, Wd);
T(c, X, 520, "Invited to play in an event?", { size: 15, weight: 700, color: W.fg });
T(c, X, 546, "It shows up here when the organizer adds your email, or open the sign-up link they sent you.", { size: 14, color: W.muted, w: 760 });
T(c, X, 600, "Already running games in BLUFOR Tracking?", { size: 15, weight: 700, color: W.fg });
T(c, X, 626, "Start from one of those games: Planning copies its units and players (callsign, unit, role) into a new event. Later, Planning creates the Tracking games for you.", { size: 14, color: W.muted, w: 760, lh: 1.5 });
return b.name;
