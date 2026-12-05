// @page 03 · Organizer home + create event
// C01 Create event 1 of 4: basics. Draft is saved after this step; nothing is public until Publish.
const b = board("C01 · Create event 1 of 4: basics — desktop 1440", 0, 1100, 1440, 1000);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 944, W.bg);
const X = 280;
T(c, X, 28, "New event", { size: 13, color: W.muted }); T(c, X, 48, "Create an event", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Basics", "Sides", "Players", "Review"], 1, { w: 880 });
const f = flow(156, 22);
f(wInput(c, X, f.y, "Event name", { w: 560, value: "OP: KESTREL RIDGE", req: true, focus: true, hint: "Players see this name everywhere, also in BLUFOR Tracking." }));
const dy = f.y;
wInput(c, X, dy, "Starts", { w: 200, value: "Sat, Dec 12, 2026", suffix: "calendar", req: true });
wInput(c, X + 214, dy, "Gate opens", { w: 140, value: "07:00", suffix: "clock" });
wInput(c, X + 368, dy, "Ends", { w: 200, value: "Sun, Dec 13, 2026", suffix: "calendar", req: true });
wInput(c, X + 582, dy, "Time zone", { w: 260, value: "Central (America/Chicago)", suffix: "chevDown" });
f.y = dy + 80;
f(wInput(c, X, f.y, "Location", { w: 560, value: "Kestrel Ranch, 1200 Ranch Rd, Dripping Springs, TX", suffix: "search", hint: "Used for the map start point and the gate directions players get." }));
const mp = G(c, "location preview", X + 582, dy + 80, 260, 96, null, { r: 10, stroke: W.line });
aerial(mp, 0, 0, 260, 96, 11); E(mp, 120, 38, 20, 20, W.accent, { stroke: "#FFFFFF", sw: 3 });
f(textarea(c, X, f.y, 842, 120, "Short description (public on the sign-up page)", "Two-day milsim on 600 acres. Task Force Raven holds the ridge; Red Cell has the town. Night op Saturday 19:00–23:00. Bring red lights and 2 L of water.", {}));
f(wInput(c, X, f.y, "Organizer contact shown to players", { w: 560, value: "ops@kestrelranch.example", hint: "Shown on the sign-up page and in emails. Not your login email unless you choose it." }));
actionBar(b, 1000 - 72, "Cancel", [["Save draft", "ghost"], ["Next: sides", "primary"]], { x: X, note: "" });
return b.name;
