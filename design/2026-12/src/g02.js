// @page 07 · Send to Tracking (handoff)
// G02 Go live, step 2: confirm. Order of steps: games, staff, units, roster, map, Event briefing, first order — and only
// then the invites and emails (B3). Rostered players need no code: Tracking's invite email signs them in by email (B2).
const b = board("G02 · Send Raven to Tracking: confirm (dialog) — desktop 1440", 1540, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Send Raven to BLUFOR Tracking", null);
const m = wModal(b, 640, 700, "Send Raven on Fri Dec 11, 18:00?");
T(m, 24, 60, "At 18:00 BLUFOR creates Raven's game in Tracking with your account (the time moves with the date). Players get our email after every part arrived.", { size: 14.5, color: W.fg, w: 592, lh: 1.5 });
const dl = G(m, "offline map reminder", 24, 136, 592, 150, "#142A20", { r: 10, stroke: "#24563D" });
IC(dl, "download", 16, 16, 22, LIME); T(dl, 50, 14, "Players must download the map in Tracking", { size: 15, weight: 700, color: W.fg, w: 520 });
T(dl, 50, 40, "There is little signal at Kestrel Ranch. BLUFOR Planning is online only; the offline map, roster and Event briefing live in BLUFOR Tracking. The map for this AO is " + PACK.size + ".", { size: 13.5, color: W.fg, w: 524, lh: 1.5 });
link(dl, 50, 116, "Help page: download the map before you go", { size: 14 }); newWork(dl, 360, 116, "NEW HELP PAGE");
T(m, 24, 306, "Players get", { size: 15, weight: 700, color: W.fg });
wCheck(m, 24, 336, true, "Our email to the 141 confirmed players: App Store and Google Play links, sign in with this email", { w: 592 });
wCheck(m, 24, 378, true, "The first order in Raven's game: “Download the event map before you drive out”", { w: 592 });
wCheck(m, 24, 420, false, "A reminder at 20:00 the night before: download the map", { w: 592 });
T(m, 24, 470, "Walk-ups use Raven's invite code (until Sun Dec 13, 09:00). They pick a callsign in the app; you place them.", { size: 13.5, color: W.muted, w: 592 });
T(m, 24, 532, "After sending", { size: 15, weight: 700, color: W.fg });
T(m, 24, 558, "You keep planning here. Changes reach Tracking only when you send them (Send update). The apps pick them up the next time they check in.", { size: 13.5, color: W.muted, w: 592, lh: 1.5 });
wBtn(m, 640 - 24 - 200, 700 - 64, "Schedule for 18:00", { w: 200 }); wBtn(m, 640 - 24 - 200 - 12 - 100, 700 - 64, "Back", { kind: "ghost", w: 100 });
return b.name;
