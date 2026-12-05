// @page 06 · Players
// P08 Request a change on a phone (REQUIREMENTS §5 roster change workflow): what, why, and the pending state after.
const b = board("P08 · Request a squad change — mobile 390", 6580, 0, 390, 960);
let y = mHeader(b, { back: true, title: "Request a change", sub: EV.name, user: ["WR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const now = card(c, 16, 16, 358, 64, { name: "now" }); kicker(now, 16, 12, "You are in", { size: 10.5 }); T(now, 16, 32, "1st Plt › 1-1 Viper · Task Force Raven", { size: 14.5, weight: 600, color: W.fg });
wLabel(c, 16, 98, "What do you want?");
[["Move to another squad", true], ["Move to another platoon", false], ["Something else", false]].forEach(([t, on], i) => { radio(c, 16, 124 + i * 36, on); T(c, 48, 124 + i * 36, t, { size: 15, color: W.fg }); });
wLabel(c, 16, 240, "Which squad? (optional)"); wSelect(c, 16, 260, 358, "1-2 Dagger (8/10)");
textarea(c, 16, 312, 358, 120, "Why", "Please put me with my team Bravo-6 in 1-2.", {});
T(c, 16, 460, "Raven's leaders decide. You get an email either way; your squad stays the same until then.", { size: 13, color: W.muted, w: 358, lh: 1.45 });
wBtn(c, 16, 510, "Send request", { w: 358, h: 48 });
T(c, 16, 566, "If it is approved after Raven is in Tracking, your squad there changes when Raven's leaders send the update.", { size: 12.5, color: W.muted, w: 358, lh: 1.45 });
kicker(c, 16, 620, "After sending");
const pd = card(c, 16, 644, 358, 96, { name: "pending state", stroke: "#5A4520" });
chip(pd, 16, 14, "Waiting", "warn", { dot: true }); T(pd, 16, 44, "Move to 1-2 Dagger · sent 12 min ago", { size: 14, color: W.fg }); link(pd, 16, 66, "Cancel request", { size: 13.5, color: W.err });
mUrl(b, PLAN_URL + "/f/raven-kestrel-ridge/request");
return b.name;
