// @page 05 · Briefing, maps, comms
// CM1 Announcements: email to a chosen audience, with recipient count and history (REQUIREMENTS §4 Notifications).
const b = board("CM1 · Announcements — desktop 1440", 0, 2400, 1440, 960);
pHeader(b);
const c = pSide(b, "Announcements");
pTitle(c, "Announcements", "Write it once: copy it into your Facebook group or group text, and Planning emails it too. On game day, use orders in BLUFOR Tracking.", { subW: 1000 });
const k = card(c, 40, 140, 640, 640, { name: "compose" });
T(k, 24, 20, "New announcement", { size: 17, weight: 700, color: W.fg });
wLabel(k, 24, 58, "To");
const aud = [["Everyone on Raven", true], ["Leaders only", false], ["Co-leaders", false], ["Not in a squad yet", false], ["No BLUFOR account yet", false]];
let ax = 24, ay = 80; aud.forEach(([t, on]) => { const w = tw(t, 13.5, 600) + 30; if (ax + w > 616) { ax = 24; ay += 42; }
  const g = G(k, "audience: " + t, ax, ay, w, 34, on ? "#18213A" : W.panel, { r: 17, stroke: on ? W.accent : W.line }); TC(g, 0, 0, 34, t, { size: 13.5, weight: 600, color: on ? "#7FA6FF" : W.fg, w, align: "center" }); ax += w + 8; });
T(k, 24, ay + 46, "Copy for anywhere · email to 164 Raven players · 157 also see it on their Raven page", { size: 13, color: W.muted });
wInput(k, 24, ay + 80, "Subject", { w: 592, value: "Gate moves to 06:30 Saturday" });
textarea(k, 24, ay + 158, 592, 170, "Message", "The event moved the gate to 06:30 (chrono lines were long last time). Game start (09:00) does not change.\n\nRaven forms up at FOB North at 08:15.\n— BARON", {});
wCheck(k, 24, ay + 366, true, "Also pin it on Raven's page", { w: 300 }); chip(k, 340, ay + 364, "From an Event facts change", "muted");
wBtn(k, 24, 640 - 60, "Copy for Facebook group / group text", { w: 330, icon: "copy" }); wBtn(k, 640 - 24 - 220, 640 - 60, "Also email 164 players", { kind: "ghost", w: 220, icon: "mail" });
const h = card(c, 696, 140, 456, 640, { name: "history" });
T(h, 20, 20, "Sent", { size: 17, weight: 700, color: W.fg });
const sent = [["Comms published", "Everyone on Raven · Dec 3", "157 delivered · 3 bounced"], ["Night op kit list", "Everyone on Raven · Nov 30", "150 delivered"], ["Raven link is open", "Everyone on Raven · Nov 20", "1 failed: retrying"], ["Leaders call Sunday 20:00", "Leaders only · Nov 18", "16 delivered"]];
sent.forEach(([t, s, st], i) => { const ry = 60 + i * 76; T(h, 20, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 416 }); T(h, 20, ry + 22, s, { size: 13, color: W.muted }); T(h, 20, ry + 42, st, { size: 13, color: st.includes("bounced") || st.includes("failed") ? W.warn : W.ok }); if (i < 3) hr(h, 20, ry + 68, 416); });
link(h, 20, 380, "See the 3 bounced addresses", { size: 14 }); T(h, 20, 406, "Players with an account change their own email in Settings; you can fix only imported addresses.", { size: 13, color: W.muted, w: 416, lh: 1.45 });
return b.name;
