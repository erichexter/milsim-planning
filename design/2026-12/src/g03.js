// @page 07 · Send to Tracking (handoff)
// G03 In Tracking (Tracking state: Scheduled). "Live" is used only when Tracking says Active (M2). Join links show the real
// expiry and uses (B2). No gate QR image in Planning: it lasts 4 hours, so it is made on game morning in Tracking.
const b = board("G03 · In Tracking: links, sign-ups, updates — desktop 1440", 4620, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Go live", { status: "In Tracking · Sat 09:00", statusKind: "ready", sent: true });
pTitle(c, "In BLUFOR Tracking", null);
T(c, 40, 72, "Sent Fri Dec 11, 18:00 · 2 games, Scheduled · game starts Sat Dec 12, 09:00", { size: 14.5, color: W.muted });
const op = G(c, "open in Tracking (picker)", 1152 - 230, 30, 230, 40, W.accent, { r: 8 }); IC(op, "ext", 14, 10, 20, "#FFFFFF"); TC(op, 44, 0, 40, "Open in Tracking", { size: 15, weight: 600, color: "#FFFFFF" }); IC(op, "chevDown", 200, 11, 18, "#FFFFFF");
const mn = G(c, "picker menu (open)", 1152 - 230, 76, 230, 92, W.panel, { r: 8, stroke: W.line });
[["Raven game", FX.blu], ["Red Cell game", FX.red]].forEach(([t, col], i) => { R(mn, 14, 14 + i * 40, 4, 22, col, { r: 2 }); TC(mn, 28, 8 + i * 40, 34, t, { size: 14, color: W.fg }); });
const up = G(c, "pending updates", 40, 116, 860, 64, "#2B2414", { r: 10, stroke: "#5A4520" });
IC(up, "refresh", 16, 21, 22, W.warn); T(up, 50, 12, "7 changes are not in Tracking yet", { size: 15, weight: 700, color: W.fg }); T(up, 50, 34, "2 moves (1 conflict) · side switch · role · Schedule · new point · 1 rename (not supported)", { size: 13, color: W.muted, w: 620 });
wBtn(up, 860 - 16 - 190, 13, "Review and send", { w: 190, h: 38 });
const jl = card(c, 40, 196, 548, 390, { name: "join links" });
T(jl, 24, 20, "Join links for walk-ups", { size: 17, weight: 700, color: W.fg });
T(jl, 24, 46, "Rostered players don't need them: they get Tracking's invite email.", { size: 13, color: W.muted, w: 500 });
[["Raven", "K7MP-2RQX", "22 of 181 uses", FX.blu], ["Red Cell", "R4TN-8WQZ", "9 of 163 uses", FX.red]].forEach(([n, code, u, col], i) => { const ly = 84 + i * 70;
  R(jl, 24, ly + 4, 4, 40, col, { r: 2 }); T(jl, 38, ly, n, { size: 14, weight: 700, color: W.fg }); T(jl, 130, ly, "…/join?c=" + code, { size: 13.5, color: W.fg, font: MONO });
  T(jl, 38, ly + 24, "Works until Sun Dec 13, 09:00 · " + u, { size: 13, color: W.muted }); IC(jl, "copy", 500, ly, 20, LINK); });
hr(jl, 24, 232, 500);
T(jl, 24, 250, "Gate QR", { size: 17, weight: 700, color: W.fg });
T(jl, 24, 276, "Make it on game morning in BLUFOR Tracking (Game → Invite players → Gate QR). It lasts 4 hours and allows 30 uses unless you raise it (max 300).", { size: 13, color: W.muted, w: 500, lh: 1.5 });
T(jl, 24, 340, "Sides over 300 players get one link per platoon (needs no Tracking change), or a higher limit (Tracking change).", { size: 12.5, color: W.muted, w: 500, lh: 1.45 });
const jn = card(c, 604, 196, 548, 390, { name: "signed up in Tracking" });
T(jn, 24, 20, "Players in Tracking", { size: 17, weight: 700, color: W.fg }); T(jn, 24, 46, "From BLUFOR Tracking · updated 1 min ago", { size: 13, color: W.muted });
T(jn, 24, 78, "241", { size: 40, weight: 800, color: W.fg }); T(jn, 110, 96, "of 312 signed in", { size: 15, color: W.muted }); bar(jn, 24, 136, 500, 241 / 312, { color: W.ok, h: 8 });
[["Task Force Raven", "132 / 164", FX.blu], ["Red Cell", "109 / 148", FX.red], ["Phone ready (key registered)", "198 / 312", W.muted]].forEach(([n, v, col], i) => { const ry = 168 + i * 40; R(jn, 24, ry + 2, 4, 18, col, { r: 2 }); T(jn, 38, ry, n, { size: 14, color: W.fg }); rlink(jn, 524, ry, v, { size: 14, color: W.fg, weight: 600, font: MONO }); });
hr(jn, 24, 296, 500);
wBtn(jn, 24, 318, "Remind the 71", { kind: "ghost", w: 160, icon: "mail" }); link(jn, 200, 328, "See who");
const dl = card(c, 40, 602, 1112, 96, { name: "map download reminder", fill: "#142A20", stroke: "#24563D" });
IC(dl, "download", 20, 20, 24, LIME); T(dl, 60, 18, "Remind players to download the map", { size: 15, weight: 700, color: W.fg });
T(dl, 60, 42, "The map, roster and Event briefing work without signal only after the download. Tracking does not report who downloaded.", { size: 13.5, color: W.fg, w: 820, lh: 1.45 });
rlink(dl, 1092, 20, "Send the reminder again");
return b.name;
