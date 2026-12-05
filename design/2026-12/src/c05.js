// @page 03 · Home + start a plan
// C05 Plan my side 1 of 3 on a phone: event name, dates, field; one column; step counter.
const b = board("C05 · Plan my side 1 of 3: the event — mobile 390", 6160, 1100, 390, 900);
let y = mHeader(b, { back: true, title: "Plan my side", sub: "Step 1 of 3 · Event" });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
steps(c, 16, 14, 358, 3, 1);
const f = flow(40, 16);
f(wInput(c, 16, f.y, "Event name", { w: 358, value: "OP: KESTREL RIDGE", req: true }));
f(wInput(c, 16, f.y, "Starts", { w: 358, value: "Sat, Dec 12, 2026 · 09:00", suffix: "calendar", req: true }));
f(wInput(c, 16, f.y, "Ends", { w: 358, value: "Sun, Dec 13, 2026 · 13:00", suffix: "calendar" }));
f(wInput(c, 16, f.y, "Field", { w: 358, value: "Kestrel Ranch, Dripping Springs, TX", suffix: "search", req: true }));
T(c, 16, f.y, "Private to you. The event and the other side do not need BLUFOR.", { size: 13, color: W.muted, w: 358 });
wBtn(c, 16, f.y + 60, "Next: your side", { w: 358, h: 46 });
mUrl(b, PLAN_URL + "/new");
return b.name;
