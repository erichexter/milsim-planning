// @page 03 · Organizer home + create event
// C05 Create event 1 of 4 on a phone: same fields, one column; step counter instead of the step bar.
const b = board("C05 · Create event 1 of 4: basics — mobile 390", 6160, 1100, 390, 1160);
let y = mHeader(b, { back: true, title: "New event", sub: "Step 1 of 4 · Basics" });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
steps(c, 16, 14, 358, 4, 1);
const f = flow(38, 16);
f(wInput(c, 16, f.y, "Event name", { w: 358, value: "OP: KESTREL RIDGE", req: true }));
f(wInput(c, 16, f.y, "Gate opens", { w: 358, value: "Sat, Dec 12, 2026 · 06:30", suffix: "calendar", req: true }));
f(wInput(c, 16, f.y, "Game starts", { w: 358, value: "Sat, Dec 12, 2026 · 09:00", suffix: "calendar", req: true }));
f(wInput(c, 16, f.y, "Game ends", { w: 358, value: "Sun, Dec 13, 2026 · 13:00", suffix: "calendar", req: true }));
f(wInput(c, 16, f.y, "Time zone", { w: 358, value: "Central (America/Chicago)", suffix: "chevDown" }));
f(wInput(c, 16, f.y, "Location", { w: 358, value: "Kestrel Ranch, Dripping Springs, TX", suffix: "search" }));
f(textarea(c, 16, f.y, 358, 96, "Short description (public)", "Two-day milsim on 600 acres. Task Force Raven holds the ridge; Red Cell has the town.", {}));
wBtn(c, 16, f.y + 4, "Next: sides", { w: 358, h: 46 }); wBtn(c, 16, f.y + 60, "Save draft", { kind: "ghost", w: 172, h: 42 }); wBtn(c, 202, f.y + 60, "Cancel", { kind: "ghost", w: 172, h: 42 });
mUrl(b, PLAN_URL + "/new");
return b.name;
