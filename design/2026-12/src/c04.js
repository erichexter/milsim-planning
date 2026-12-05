// @page 03 · Organizer home + create event
// C04 Create event 4 of 4: review. Creates a draft; Publish is a separate, explicit step.
const b = board("C04 · Create event 4 of 4: review — desktop 1440", 4620, 1100, 1440, 1000);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 280;
T(c, X, 28, "New event · OP: KESTREL RIDGE (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "Review", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Basics", "Sides", "Players", "Review"], 4, { w: 880 });
const sec = [["Basics", [["Name", "OP: KESTREL RIDGE"], ["When", "Sat Dec 12, 07:00 gate – Sun Dec 13, 2026 (Central time)"], ["Where", "Kestrel Ranch, 1200 Ranch Rd, Dripping Springs, TX"]]],
  ["Sides", [["Task Force Raven", "BLUFOR · cap 200 · leader BARON"], ["Red Cell", "OPFOR · cap 200 · leader invite not accepted yet"]]],
  ["Players", [["Sign-up link", "Opens when you publish · closes Dec 10, 23:59 · waitlist on"], ["Questions", "Callsign, team, ticket number, waiver, emergency contact"], ["Places", "First come, first served"]]]];
let y = 152; sec.forEach(([h, rows]) => { const k = card(c, X, y, 880, 56 + rows.length * 36, { name: "review: " + h });
  T(k, 24, 18, h, { size: 16, weight: 700, color: W.fg }); rlink(k, 856, 18, "Edit");
  rows.forEach(([l, v], i) => { T(k, 24, 54 + i * 36, l, { size: 14, color: W.muted, w: 180 }); T(k, 220, 54 + i * 36, v, { size: 14, color: v.includes("not accepted") ? W.warn : W.fg, w: 630 }); });
  y += 56 + rows.length * 36 + 14; });
note(c, X, y + 6, 880, "The event stays a draft (saved since step 1): only you and co-organizers see it. Next you build the briefing and maps; Publish on the event page opens sign-up.", "info");
actionBar(b, 1000 - 72, "Back", [["Finish and open the event", "primary"]], { x: X });
return b.name;
