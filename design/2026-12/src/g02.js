// @page 07 · Go live (handoff to Tracking)
// G02 Go live, step 2: confirm. Crosses the online/offline line: remind players to download the map in Tracking.
const b = board("G02 · Go live: confirm (dialog) — desktop 1440", 1540, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Go live in BLUFOR Tracking", null);
const m = wModal(b, 640, 700, "Go live on Fri Dec 11, 18:00?");
T(m, 24, 60, "At 18:00 BLUFOR creates 2 games in BLUFOR Tracking (OP: KESTREL RIDGE · Raven and · Red Cell) and sends each player the join link for their side.", { size: 14.5, color: W.fg, w: 592, lh: 1.5 });
const dl = G(m, "offline map reminder", 24, 118, 592, 166, "#142A20", { r: 10, stroke: "#24563D" });
IC(dl, "download", 16, 16, 22, LIME); T(dl, 50, 14, "Players must download the map in Tracking", { size: 15, weight: 700, color: W.fg, w: 520 });
T(dl, 50, 40, "There is little signal at Kestrel Ranch. BLUFOR Planning is online only; the offline map, roster and orders live in BLUFOR Tracking. The pack for this AO is about 180 MB (zoom 13–19).", { size: 13.5, color: W.fg, w: 524, lh: 1.5 });
link(dl, 50, 128, "How players download maps (Tracking docs) ↗", { size: 13.5 });
T(m, 24, 304, "Send to players", { size: 15, weight: 700, color: W.fg });
wCheck(m, 24, 334, true, "Email the join link + the map download reminder to 312 players", { w: 592 });
wCheck(m, 24, 368, true, "Pin “Download the map before you drive out” as the first order in Tracking", { w: 592 });
wCheck(m, 24, 402, false, "Also send a reminder at 06:00 on game day to players who have not joined", { w: 592 });
T(m, 24, 450, "After go-live", { size: 15, weight: 700, color: W.fg });
T(m, 24, 476, "You keep planning here. Changes do not reach Tracking by themselves: they wait in “Send update to Tracking” so nothing moves under a player in the field without you choosing it.", { size: 13.5, color: W.muted, w: 592, lh: 1.5 });
wBtn(m, 640 - 24 - 200, 700 - 64, "Schedule go-live", { w: 200 }); wBtn(m, 640 - 24 - 200 - 12 - 100, 700 - 64, "Back", { kind: "ghost", w: 100 });
return b.name;
