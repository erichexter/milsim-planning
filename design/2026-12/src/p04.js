// @page 06 · Players
// P04 Signed up: what happens next, and the one action that matters in the field (get BLUFOR Tracking).
const b = board("P04 · You joined Raven — mobile 390", 2520, 0, 390, 900);
let y = mHeader(b, { user: ["DR"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
const ok = G(c, "done", 155, 30, 80, 80, "#142A20", { r: 40 }); IC(ok, "check", 20, 20, 40, W.ok, 3);
T(c, 16, 130, "You joined Raven", { size: 24, weight: 800, color: W.fg, w: 358, align: "center" });
T(c, 16, 166, "VIPER · Task Force Raven · OP: KESTREL RIDGE", { size: 14, color: W.muted, w: 358, align: "center" });
const nx = card(c, 16, 210, 358, 252, { name: "what next" });
T(nx, 18, 16, "What happens next", { size: 16, weight: 700, color: W.fg });
[["Before Raven's link closes", "Raven's leaders put you in a squad and email you."], ["Any time", "Read Raven's briefing and map."], ["When BARON sends Raven", "Raven opens in BLUFOR Tracking and we email you. Download the map there before you drive out."]].forEach(([w, t], i) => { const ry = 50 + i * 64;
  E(nx, 18, ry + 4, 10, 10, i === 2 ? LIME : W.accent); T(nx, 40, ry, w, { size: 13, weight: 700, color: W.fg }); T(nx, 40, ry + 20, t, { size: 13.5, color: W.muted, w: 300, lh: 1.4 }); });
wBtn(c, 16, 478, "Open my Raven page", { w: 358, h: 48 });
const tk = card(c, 16, 542, 358, 120, { name: "get Tracking", fill: "#142A20", stroke: "#24563D" });
wedge(tk, 16, 16, 40); T(tk, 68, 16, "Get BLUFOR Tracking", { size: 15, weight: 700, color: W.fg }); T(tk, 68, 40, "Sign in with the same account. Your squad shows up there when BARON sends Raven.", { size: 13, color: W.fg, w: 274, lh: 1.45 });
link(tk, 68, 86, "App Store", { size: 13.5 }); link(tk, 160, 86, "Google Play", { size: 13.5 });
mUrl(b, PLAN_URL + "/join/raven-kestrel-ridge/done");
return b.name;
