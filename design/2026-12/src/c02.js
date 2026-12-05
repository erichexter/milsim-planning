// @page 03 · Organizer home + create event
// C02 Create event 2 of 4: sides. Factions (BLUFOR/OPFOR/...), color, cap, faction leader by email.
const b = board("C02 · Create event 2 of 4: sides — desktop 1440", 1540, 1100, 1440, 1000);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 280;
T(c, X, 28, "New event · OP: KESTREL RIDGE (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Sides and factions", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Basics", "Sides", "Players", "Review"], 2, { w: 880 });
T(c, X, 152, "Each faction gets its own roster, units and briefing sections. When you send it to Tracking, each faction becomes its own game in BLUFOR Tracking, so a side never sees the other side's players.", { size: 14.5, color: W.muted, w: 860, lh: 1.45 });
const facs = [["Task Force Raven", "BLUFOR", FX.blu, "200", "baron@example.com", "Chris Tan (BARON) · has a BLUFOR account · invite goes out at Publish"], ["Red Cell", "OPFOR", FX.red, "200", "riley.s@example.com", "No account yet · invite goes out at Publish"]];
facs.forEach(([n, side, col, cap, lead, ls], i) => { const k = card(c, X, 204 + i * 214, 880, 198, { name: "faction: " + n });
  R(k, 0, 0, 6, 198, col, { r: 0 }); T(k, 28, 18, "Faction " + (i + 1), { size: 13, weight: 700, color: W.muted });
  rlink(k, 860, 18, "Remove", { color: W.err, size: 13.5 });
  wInput(k, 28, 46, "Name", { w: 300, value: n, req: true });
  wSelect(k, 344, 66, 150, side); wLabel(k, 344, 46, "Side");
  wLabel(k, 510, 46, "Color"); const sw = G(k, "color", 510, 66, 64, 36, W.panel, { r: 8, stroke: W.line }); R(sw, 10, 9, 18, 18, col, { r: 4 }); IC(sw, "chevDown", 38, 9, 18, W.muted);
  wInput(k, 590, 46, "Player cap", { w: 120, value: cap, mono: true });
  wInput(k, 28, 118, "Faction leader (email)", { w: 400, value: lead }); T(k, 444, 148, ls, { size: 13, color: ls.includes("No account") ? W.warn : W.ok, w: 400 }); });
const add = G(c, "add faction", X, 640, 880, 52, null, { r: 10 }); add.strokes = SK("#3A4050", 1.5, { dash: true });
IC(add, "plus", 330, 15, 20, W.accent); TC(add, 358, 0, 52, "Add a side", { size: 14.5, weight: 600, color: LINK });
note(c, X, 716, 880, "Only one side, for example a training day? Keep one faction. You can add or rename factions until you send the event to Tracking.", "info");
actionBar(b, 1000 - 72, "Back", [["Save draft", "ghost"], ["Next: players", "primary"]], { x: X });
return b.name;
