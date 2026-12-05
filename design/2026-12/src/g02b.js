// @page 07 · Send to Tracking (handoff)
// G02b Scheduled (M3): between "Schedule" and 18:00. Banner on every page, change or cancel, edits flow in
// automatically, and a hold when a required check breaks.
const b = board("G02b · Send to Tracking scheduled (on hold) — desktop 1440", 3080, 0, 1440, 900);
pHeader(b);
const c = pSide(b, "Overview", { status: "Sending Fri 18:00", statusKind: "draft" });
const hb = G(c, "scheduled banner (every page)", 40, 20, 1112, 52, "#2B2414", { r: 10, stroke: "#5A4520" });
IC(hb, "hourglass", 16, 16, 20, W.warn); TC(hb, 46, 0, 52, "On hold: Red Cell has no faction leader. Sending to Tracking at Fri 18:00 waits until it is fixed.", { size: 14, weight: 600, color: W.fg, w: 760 });
wBtn(hb, 1112 - 16 - 150, 8, "Fix it", { w: 150, h: 36 });
T(c, 40, 100, EV.name, { size: 26, weight: 700, color: W.fg });
const k = card(c, 40, 150, 640, 330, { name: "schedule" });
T(k, 24, 20, "Sending to BLUFOR Tracking", { size: 17, weight: 700, color: W.fg });
T(k, 24, 52, "Fri Dec 11, 18:00 (Central time) · scheduled by Hex on Thu Dec 10", { size: 14, color: W.fg });
T(k, 24, 88, "Until then your edits go in automatically; nothing needs to be sent twice.", { size: 13.5, color: W.muted, w: 592 });
const hold = G(k, "hold reason", 24, 128, 592, 92, "#2E1A1A", { r: 8, stroke: "#7A2E2A" });
IC(hold, "warn", 12, 14, 18, W.err); T(hold, 40, 12, "Required check failed at 14:02", { size: 14, weight: 700, color: W.fg });
T(hold, 40, 36, "Riley Shaw (GHOST) was removed as Red Cell faction leader. We emailed you. If nobody is set by 18:00, sending waits and we email again.", { size: 13, color: W.muted, w: 536, lh: 1.45 });
wBtn(k, 24, 250, "Change time", { kind: "ghost", w: 150 }); wBtn(k, 186, 250, "Send now", { kind: "ghost", w: 130, disabled: true }); wBtn(k, 328, 250, "Cancel sending", { kind: "danger", w: 170 });
return b.name;
