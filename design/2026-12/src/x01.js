// @page 08 · Settings + states
// X01 Offline + unsaved changes: Planning is online-only. One banner when the connection drops; edits stay on the page;
// leaving with unsaved edits asks first. No offline mode, no sync queue (that is Tracking's job).
const b = board("X01 · Offline banner and unsaved changes — desktop 1440", 4620, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Briefing");
offlineBanner(c, 40, 20, 1112);
T(c, 40, 84, "Briefing", { size: 26, weight: 700, color: W.fg });
const ed = card(c, 40, 132, 760, 420, { name: "editor (still editable, Publish disabled)" });
wInput(ed, 20, 18, "Section title", { w: 720, value: "Schedule" });
const body = G(ed, "body", 20, 92, 720, 240, W.panel, { r: 8, stroke: W.line });
T(body, 16, 14, "Sat 06:30  Gate opens, chrono\nSat 08:30  Safety brief (all)\nSat 09:00  Game on", { size: 14, color: W.fg, font: MONO, w: 680, lh: 1.7 });
chip(ed, 20, 352, "Unsaved changes", "warn", { dot: true });
wBtn(ed, 720 - 170 + 20, 346, "Publish changes", { w: 170, disabled: true });
T(ed, 20, 388, "Publish, Send and Schedule are off until you reconnect. Map edits wait on this device.", { size: 12.5, color: W.muted });
const m = wModal(b, 520, 300, "Leave without saving?");
T(m, 24, 60, "Your changes to “Schedule” are not saved. If you leave, they are lost.", { size: 14.5, color: W.fg, w: 472, lh: 1.5 });
T(m, 24, 116, "You are offline: Save draft is off until you reconnect. Your text is kept on this device, even if the tab closes.", { size: 13.5, color: W.muted, w: 472, lh: 1.5 });
wBtn(m, 520 - 24 - 150, 300 - 64, "Stay on page", { w: 150 }); wBtn(m, 520 - 24 - 150 - 12 - 160, 300 - 64, "Leave and lose", { kind: "danger", w: 160 });
return b.name;
