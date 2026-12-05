// @page 08 · Settings + states
// X02 Empty states (Minor 21): briefing, maps, change requests, announcements, game day before the gate opens.
const b = board("X02 · Empty states — desktop 1440", 7700, 0, 1440, 900);
const c = G(b, "content", 0, 0, 1440, 900, W.bg);
T(c, 60, 40, "Empty states", { size: 26, weight: 800, color: W.fg });
const es = [["book", "No briefing sections yet", "Start with the outline: Situation, Mission, Schedule, What to bring, Rules.", "Add the outline"],
  ["map", "No AO yet", "Draw the play area first. Tracking needs it, and it sets the offline map for players.", "Draw the AO"],
  ["inbox", "No change requests", "Players ask from their event page. You get an email for each one.", ""],
  ["mail", "Nothing sent yet", "Write it once: copy it for your Facebook group or group text, and Planning emails it too.", "Write one"],
  ["qr", "Gate opens Sat 06:30", "Who checked in to Tracking shows here on game day.", ""],
  ["users", "No players yet", "Upload the ticket export, paste names from Facebook or a group chat, or share the Raven link.", "Paste or import"]];
es.forEach(([ic, t, s, a], i) => { const x = 60 + (i % 3) * 448, y = 100 + Math.floor(i / 3) * 340; const k = card(c, x, y, 432, 316, { name: "empty: " + t });
  iconTile(k, 24, 28, ic, W.muted, W.ink, 52); T(k, 24, 100, t, { size: 18, weight: 700, color: W.fg, w: 384 }); T(k, 24, 132, s, { size: 14, color: W.muted, w: 384, lh: 1.5 });
  if (a) wBtn(k, 24, 236, a, { w: tw(a, 15, 600) + 40 }); });
return b.name;
