// @page 03 · Organizer home + create event
// O05 My events, could not load: says what failed, keeps the page frame, Try again; no data invented.
const b = board("O05 · My events, could not load — desktop 1440", 6110, 0, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 160, Wd = 1120;
T(c, X, 36, "Events", { size: 28, weight: 700, color: W.fg });
tabsRow(c, X, 96, ["Upcoming", "Past"], "Upcoming", { w: Wd });
const k = card(c, X, 170, Wd, 220, { name: "error card", stroke: "#5A2A26" });
iconTile(k, 28, 28, "warn", W.err, "#2E1A1A", 48);
T(k, 96, 30, "Your events did not load", { size: 20, weight: 700, color: W.fg });
T(k, 96, 62, "BLUFOR did not answer (error 503). Your events are safe; nothing was changed. Try again in a moment.", { size: 14.5, color: W.muted, w: 900, lh: 1.5 });
wBtn(k, 96, 120, "Try again", { w: 130, icon: "refresh" }); link(k, 246, 130, "Status page");
T(k, 96, 178, "Error id 7f3a-91c2 · tell support this id if it keeps happening.", { size: 12.5, color: W.muted, font: MONO });
return b.name;
