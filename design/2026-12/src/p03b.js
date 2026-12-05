// @page 06 · Players
// P03b Raven's waitlist after joining it (M10): position, an offer with its deadline, an expired offer, moved in.
// Offer window = the shortest of 48 h, time to the link closing, time to sending Raven to Tracking.
const b = board("P03b · Raven waitlist: position, offer, expired, in — mobile 390", 5530, 0, 390, 1000);
let y = mHeader(b, { user: ["MO"] });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
T(c, 16, 16, SIDE.name, { size: 20, weight: 800, color: W.fg });
const st = [["On the waitlist", "hourglass", W.warn, "#2B2414", "You are #4 on Raven's waitlist. We email you if a place opens.", [["Leave the waitlist", "link", W.err]]],
  ["A place opened for you", "userPlus", W.ok, "#142A20", "Confirm by Wed Dec 9, 18:00 (time left: 31 h) or it goes to the next person.", [["Confirm my place", "btn"], ["No thanks", "link", W.muted]]],
  ["Offer expired", "clock", W.muted, W.ink, "You did not confirm in time. You are back at #9 on the waitlist.", []],
  ["You are in", "check", W.ok, "#142A20", "You have a place on Raven. Your Raven page now shows your assignment.", [["Open my Raven page", "link", LINK]]]];
let cy = 56; st.forEach(([t, ic, col, bg, s, acts]) => { const h = acts.some(a => a[1] === "btn") ? 168 : 124; const k = card(c, 16, cy, 358, h, { name: "waitlist: " + t });
  iconTile(k, 16, 16, ic, col, bg, 36); T(k, 64, 16, t, { size: 15.5, weight: 700, color: W.fg, w: 280 }); T(k, 64, 40, s, { size: 13.5, color: W.muted, w: 280, lh: 1.45 });
  let ax = 64; acts.forEach(([l, kind, col2]) => { if (kind === "btn") { wBtn(k, 64, 104, l, { w: 180, h: 40 }); ax = 260; } else link(k, kind === "link" && acts.length > 1 ? ax : 64, h - 30, l, { color: col2, size: 14 }); });
  cy += h + 12; });
mUrl(b, PLAN_URL + "/f/raven-kestrel-ridge");
return b.name;
