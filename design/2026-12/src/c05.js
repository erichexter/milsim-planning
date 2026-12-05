// @page 03 · Organizer home + create event
// C05 Create event 1 of 4 on a phone: same fields, one column; step counter instead of the step bar.
const b = board("C05 · Create event 1 of 4: basics — mobile 390", 6160, 1100, 390, 1000);
let y = mHeader(b, { back: true, title: "New event", sub: "Step 1 of 4 · Basics" });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
steps(c, 16, 14, 358, 4, 1);
const f = flow(38, 16);
f(wInput(c, 16, f.y, "Event name", { w: 358, value: "OP: KESTREL RIDGE", req: true }));
const dy = f.y; wInput(c, 16, dy, "Starts", { w: 210, value: "Sat, Dec 12, 2026", suffix: "calendar", req: true }); wInput(c, 236, dy, "Gate opens", { w: 138, value: "07:00", suffix: "clock" }); f.y = dy + 74;
f(wInput(c, 16, f.y, "Ends", { w: 210, value: "Sun, Dec 13, 2026", suffix: "calendar", req: true }));
f(wInput(c, 16, f.y, "Time zone", { w: 358, value: "Central (America/Chicago)", suffix: "chevDown" }));
f(wInput(c, 16, f.y, "Location", { w: 358, value: "Kestrel Ranch, Dripping Springs, TX", suffix: "search" }));
f(textarea(c, 16, f.y, 358, 96, "Short description (public)", "Two-day milsim on 600 acres. Task Force Raven holds the ridge; Red Cell has the town.", {}));
wBtn(c, 16, f.y + 4, "Next: sides", { w: 358, h: 46 });
mUrl(b, PLAN_URL + "/new");
return b.name;
