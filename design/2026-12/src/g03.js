// @page 07 · Send to Tracking (handoff)
// G03 In Tracking (Tracking state: Scheduled). "Live" is used only when Tracking says Active (M2). Join links show the real
// expiry and uses (B2). No gate QR image in Planning: it lasts 4 hours, so it is made on game morning in Tracking.
const b = board("G03 · Raven in Tracking: link, sign-ins, updates — desktop 1440", 4620, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Go live", { status: "In Tracking · Sat 09:00", statusKind: "ready", sent: true });
pTitle(c, "Raven in BLUFOR Tracking", null);
T(c, 40, 72, "Sent Fri Dec 11, 18:00 · Raven's game, Scheduled · game starts Sat Dec 12, 09:00", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 210, 30, "Open in Tracking", { w: 210, icon: "ext" });
const up = G(c, "pending updates", 40, 116, 860, 64, "#2B2414", { r: 10, stroke: "#5A4520" });
IC(up, "refresh", 16, 21, 22, W.warn); T(up, 50, 12, "7 changes are not in Tracking yet", { size: 15, weight: 700, color: W.fg }); T(up, 50, 34, "2 moves (1 conflict) · AO change · role · Schedule · new point · 1 rename (not supported)", { size: 13, color: W.muted, w: 620 });
wBtn(up, 860 - 16 - 190, 13, "Review and send", { w: 190, h: 38 });
const jl = card(c, 40, 196, 548, 390, { name: "join links" });
T(jl, 24, 20, "Raven join link for walk-ups", { size: 17, weight: 700, color: W.fg });
T(jl, 24, 46, "Rostered players don't need them: they get Tracking's invite email.", { size: 13, color: W.muted, w: 500 });
[["Raven", "K7MP-2RQX", "22 of 181 uses", FX.blu]].forEach(([n, code, u, col], i) => { const ly = 84 + i * 70;
  R(jl, 24, ly + 4, 4, 40, col, { r: 2 }); T(jl, 38, ly, n, { size: 14, weight: 700, color: W.fg }); T(jl, 130, ly, "…/join?c=" + code, { size: 13.5, color: W.fg, font: MONO });
  T(jl, 38, ly + 24, "Works until Sun Dec 13, 09:00 · " + u, { size: 13, color: W.muted }); IC(jl, "copy", 500, ly, 20, LINK); });
hr(jl, 24, 232, 500);
T(jl, 24, 250, "Gate QR", { size: 17, weight: 700, color: W.fg });
T(jl, 24, 276, "Make it on game morning in BLUFOR Tracking (Game → Invite players → Gate QR). It lasts 4 hours and allows 30 uses unless you raise it (max 300).", { size: 13, color: W.muted, w: 500, lh: 1.5 });
T(jl, 24, 340, "A side over 300 players gets one link per platoon (needs no Tracking change), or a higher limit (Tracking change).", { size: 12.5, color: W.muted, w: 500, lh: 1.45 });
const jn = card(c, 604, 196, 548, 390, { name: "signed up in Tracking" });
T(jn, 24, 20, "Players in Tracking", { size: 17, weight: 700, color: W.fg }); T(jn, 24, 46, "From BLUFOR Tracking · updated 1 min ago", { size: 13, color: W.muted });
T(jn, 24, 78, "132", { size: 40, weight: 800, color: W.fg }); T(jn, 110, 96, "of 164 signed in", { size: 15, color: W.muted }); bar(jn, 24, 136, 500, 132 / 164, { color: W.ok, h: 8 });
[["Phone ready (key registered)", "104 / 164", W.muted], ["No BLUFOR account yet", "7", W.warn]].forEach(([n, v, col], i) => { const ry = 168 + i * 40; R(jn, 24, ry + 2, 4, 18, col, { r: 2 }); T(jn, 38, ry, n, { size: 14, color: W.fg }); rlink(jn, 524, ry, v, { size: 14, color: W.fg, weight: 600, font: MONO }); });
hr(jn, 24, 296, 500);
wBtn(jn, 24, 318, "Remind the 32", { kind: "ghost", w: 160, icon: "mail" }); link(jn, 200, 328, "See who");
const dl = card(c, 40, 602, 1112, 96, { name: "map download reminder", fill: "#142A20", stroke: "#24563D" });
IC(dl, "download", 20, 20, 24, LIME); T(dl, 60, 18, "Remind players to download the map", { size: 15, weight: 700, color: W.fg });
T(dl, 60, 42, "The map, roster and Event briefing work without signal only after the download. Tracking does not report who downloaded.", { size: 13.5, color: W.fg, w: 820, lh: 1.45 });
rlink(dl, 1092, 20, "Send the reminder again");
return b.name;
