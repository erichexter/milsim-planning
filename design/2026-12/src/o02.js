// @page 03 · Home + start a plan
// O02 First run. "Plan my side" is the one big choice (path A, the go-to-market case: one faction leader picks a
// system, alone). Joining a side and running a whole small-field event (path B) are quiet secondary links.
const b = board("O02 · First run: plan your side — desktop 1440", 1540, 0, 1440, 900);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 260, Wd = 920;
T(c, X, 60, "Run your side like a unit", { size: 32, weight: 800, color: W.fg });
T(c, X, 110, "You lead a faction at an event. Recruit your people, build platoons and squads, write the OPORD, draw your map, and send it to BLUFOR Tracking for game day. Nobody else has to use BLUFOR.", { size: 16, color: W.muted, w: 860, lh: 1.5 });
const k = card(c, X, 200, Wd, 220, { name: "choice: plan my side", stroke: W.accent, sw: 2 });
iconTile(k, 28, 28, "flag", LINK, "#18213A", 52);
T(k, 100, 30, "Plan my side for an event", { size: 22, weight: 700, color: W.fg });
T(k, 100, 64, "Event name, date and field, your side's name, your people. About two minutes, then your recruiting link is ready.", { size: 15, color: W.muted, w: 780, lh: 1.5 });
["Paste names from Facebook", "Your own cap and waitlist", "Private to your side"].forEach((l, i) => { IC(k, "check", 100 + i * 270, 132, 18, W.ok, 2.4); T(k, 126 + i * 270, 130, l, { size: 14, color: W.fg, w: 240 }); });
wBtn(k, 100, 164, "Plan my side", { w: 200, h: 40 });
hr(c, X, 456, Wd);
T(c, X, 484, "Joining someone's side?", { size: 15, weight: 700, color: W.fg });
T(c, X, 510, "Open the link your faction leader sent you (Facebook group, group text or email). It brings you straight to their side.", { size: 14, color: W.muted, w: 860 });
T(c, X, 560, "Running the whole event at your field?", { size: 15, weight: 700, color: W.fg });
T(c, X, 586, "For a small field's once-a-year event: copy last year's event, two sides, sign-up and gate check-in.", { size: 14, color: W.muted, w: 860 });
link(c, X, 614, "Run your field's annual event →", { size: 14 });
return b.name;
