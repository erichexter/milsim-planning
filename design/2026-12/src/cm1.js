// @page 05 · Briefing, maps, comms
// CM1 Announcements: email to a chosen audience, with recipient count and history (REQUIREMENTS §4 Notifications).
const b = board("CM1 · Announcements — desktop 1440", 0, 2400, 1440, 960);
pHeader(b);
const c = pSide(b, "Announcements");
pTitle(c, "Announcements", "Email everyone, one faction, or the leaders. Players also see it on their event page. After go-live, use Orders in BLUFOR Tracking for in-game messages.", { subW: 1000 });
const k = card(c, 40, 140, 640, 640, { name: "compose" });
T(k, 24, 20, "New announcement", { size: 17, weight: 700, color: W.fg });
wLabel(k, 24, 58, "To");
const aud = [["All players", true], ["Task Force Raven", false], ["Red Cell", false], ["Leaders only", false], ["Not assigned yet", false], ["No BLUFOR account yet", false]];
let ax = 24, ay = 80; aud.forEach(([t, on]) => { const w = tw(t, 13.5, 600) + 30; if (ax + w > 616) { ax = 24; ay += 42; }
  const g = G(k, "audience: " + t, ax, ay, w, 34, on ? "#18213A" : W.panel, { r: 17, stroke: on ? W.accent : W.line }); TC(g, 0, 0, 34, t, { size: 13.5, weight: 600, color: on ? "#7FA6FF" : W.fg, w, align: "center" }); ax += w + 8; });
T(k, 24, ay + 46, "312 players · 298 by email · 14 have no account yet (email only, no event page)", { size: 13, color: W.muted });
wInput(k, 24, ay + 80, "Subject", { w: 592, value: "Gate time moved to 06:30 Saturday" });
textarea(k, 24, ay + 158, 592, 170, "Message", "Chrono lines were long last time, so the gate opens 30 minutes earlier: 06:30. Safety brief is still 08:30.\n\nBring your BLUFOR Tracking app signed in and the event map downloaded. See you on the ridge.\n— Hex, Kestrel Ranch ops", {});
wCheck(k, 24, ay + 366, true, "Also pin it on the event page", { w: 300 });
wBtn(k, 640 - 24 - 150, 640 - 60, "Send to 312", { w: 150, icon: "send" }); wBtn(k, 640 - 24 - 150 - 12 - 156, 640 - 60, "Send test to me", { kind: "ghost", w: 156 });
const h = card(c, 696, 140, 456, 640, { name: "history" });
T(h, 20, 20, "Sent", { size: 17, weight: 700, color: W.fg });
const sent = [["Comms plan published", "All players · Dec 3", "298 delivered · 6 bounced"], ["Raven: night op kit list", "Task Force Raven · Nov 30", "160 delivered"], ["Sign-up is open", "All players · Nov 20", "1 failed: retrying"], ["Leaders call Sunday 20:00", "Leaders only · Nov 18", "22 delivered"]];
sent.forEach(([t, s, st], i) => { const ry = 60 + i * 76; T(h, 20, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 416 }); T(h, 20, ry + 22, s, { size: 13, color: W.muted }); T(h, 20, ry + 42, st, { size: 13, color: st.includes("bounced") || st.includes("failed") ? W.warn : W.ok }); if (i < 3) hr(h, 20, ry + 68, 416); });
link(h, 20, 380, "Who bounced? Fix their emails on the roster", { size: 13.5 });
return b.name;
