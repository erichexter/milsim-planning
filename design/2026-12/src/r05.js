// @page 04 · Event workspace
// R05 Change requests: players ask to move; organizer approves into a squad (with room check) or denies with a note.
const b = board("R05 · Change requests — desktop 1440", 6160, 1200, 1440, 900);
pHeader(b);
const c = pSide(b, "Change requests");
pTitle(c, "Change requests", "Players ask to move squad, platoon or side. The player gets an email when you decide.");
tabsRow(c, 40, 122, [["Waiting", "3"], ["Approved", "12"], ["Denied", "2"]], "Waiting", { w: 1112 });
const reqs = [
  ["WREN", "Al Diaz", "Now: 1st Plt · 1-1", "Please put me with my team Bravo-6 in 1-2.", "12 min ago"],
  ["MOOSE", "Pat O'Neil", "Now: not assigned", "I can only make Saturday. Any squad that leaves late is fine.", "3 h ago"],
  ["SPARROW", "Kim Vo", "Now: Red Cell · 2-3", "Switch to Task Force Raven? My friends signed up there.", "yesterday"],
];
reqs.forEach(([cs, n, now, msg, when], i) => { const sel = i === 0;
  const k = card(c, 40, 182 + i * 128, 540, 116, { name: "request: " + cs, stroke: sel ? W.accent : W.line, sw: sel ? 2 : 1 });
  T(k, 20, 16, cs, { size: 14.5, weight: 700, color: W.fg, font: MONO }); T(k, 20 + tw(cs, 14.5, 700) + 18, 17, n, { size: 14, color: W.muted });
  rlink(k, 520, 17, when, { size: 12.5, weight: 400, color: W.muted });
  T(k, 20, 42, now, { size: 13, color: W.muted }); T(k, 20, 66, "“" + msg + "”", { size: 14, color: W.fg, w: 500, lh: 1.45 }); });
// detail panel for the selected request
const d = card(c, 600, 182, 552, 496, { name: "decide: WREN" });
T(d, 24, 22, "Move WREN", { size: 18, weight: 700, color: W.fg });
T(d, 24, 52, "Al Diaz · Team Bravo-6 · Task Force Raven", { size: 13.5, color: W.muted });
wLabel(d, 24, 92, "From"); T(d, 24, 114, "1st Plt › 1-1 (9/10)", { size: 15, weight: 600, color: W.fg });
IC(d, "chevRight", 250, 104, 22, W.muted);
wLabel(d, 290, 92, "To");
wSelect(d, 290, 110, 238, "1st Plt › 1-2 (8/10)");
note(d, 24, 170, 504, "4 of the 8 players in 1-2 are on team Bravo-6.", "ok");
wInput(d, 24, 232, "Note to the player (optional)", { w: 504, value: "Done, see you at the gate." });
wCheck(d, 24, 310, true, "Email WREN and both squad leaders (VIPER, DUKE)", { w: 504 });
T(d, 24, 352, "After the event is sent to Tracking, the email says the move reaches Tracking when you send the update.", { size: 12.5, color: W.muted, w: 504, lh: 1.45 });
wBtn(d, 24, 406, "Approve and move", { w: 196 }); wBtn(d, 232, 406, "Deny…", { kind: "danger", w: 100 });
T(d, 24, 456, "Deny asks for a reason the player sees.", { size: 12.5, color: W.muted });
return b.name;
