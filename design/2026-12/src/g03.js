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
IC(up, "refresh", 16, 21, 22, W.warn); T(up, 50, 12, "9 changes are not in Tracking yet", { size: 15, weight: 700, color: W.fg }); T(up, 50, 34, "2 moves (1 conflict) · start moved · 1 removed · AO · role · Schedule · point · rename", { size: 13, color: W.muted, w: 620 });
wBtn(up, 860 - 16 - 190, 13, "Review and send", { w: 190, h: 38 });
const jl = card(c, 40, 196, 548, 390, { name: "walk-up code" });
T(jl, 24, 20, "Raven walk-up code", { size: 17, weight: 700, color: W.fg });
T(jl, 24, 46, "Players on the roster don't need it: they sign in with their email.", { size: 13, color: W.muted, w: 500 });
R(jl, 24, 88, 4, 40, FX.blu, { r: 2 }); T(jl, 38, 84, "Invite code", { size: 14, weight: 700, color: W.fg }); T(jl, 150, 84, "…/join?c=K7MP-2RQX", { size: 13.5, color: W.fg, font: MONO });
T(jl, 38, 108, "Until Sun Dec 13, 09:00 · 22 of 181 uses", { size: 13, color: W.muted }); IC(jl, "copy", 500, 84, 20, LINK);
hr(jl, 24, 150, 500);
T(jl, 24, 168, "Code joiners pick a callsign in the app and arrive with no squad. You or ATLAS place them in Tracking, or add them to the roster here first and send an update.", { size: 13, color: W.muted, w: 500, lh: 1.5 });
T(jl, 24, 252, "Tracking also has a game-morning gate QR (4 hours, 30 uses unless raised). Raven does not need it.", { size: 12.5, color: W.muted, w: 500, lh: 1.45 });
const jn = card(c, 604, 196, 548, 390, { name: "what Tracking can tell us now" });
T(jn, 24, 20, "Players in Tracking", { size: 17, weight: 700, color: W.fg }); T(jn, 24, 46, "From BLUFOR Tracking · before game day", { size: 13, color: W.muted });
T(jn, 24, 78, "164", { size: 40, weight: 800, color: W.fg }); T(jn, 110, 96, "on Raven's roster in Tracking", { size: 15, color: W.muted });
[["Emailed by Planning", "141", W.ok], ["Email not confirmed yet (sent with no role)", "23", W.warn]].forEach(([n, v, col], i) => { const ry = 140 + i * 40; R(jn, 24, ry + 2, 4, 18, col, { r: 2 }); T(jn, 38, ry, n, { size: 14, color: W.fg, w: 400 }); T(jn, 524 - 80, ry, v, { size: 14, weight: 700, color: W.fg, w: 80, align: "right", font: MONO }); });
note(jn, 24, 236, 500, "Tracking counts a player as \"checked in\" only on game day. Sign-ins and map downloads before that are not reported, so we don't show them.", "info");
wBtn(jn, 24, 318, "Resend our email to one player", { kind: "ghost", w: 270, icon: "mail" });
const dl = card(c, 40, 602, 1112, 96, { name: "map download reminder", fill: "#142A20", stroke: "#24563D" });
IC(dl, "download", 20, 20, 24, LIME); T(dl, 60, 18, "Remind players to download the map", { size: 15, weight: 700, color: W.fg });
T(dl, 60, 42, "The map, roster and Event briefing work without signal only after the download. Tracking does not report who downloaded. Our reminder goes out at 20:00 the night before.", { size: 13.5, color: W.fg, w: 820, lh: 1.45 });
rlink(dl, 1092, 20, "Send the reminder again");
return b.name;
