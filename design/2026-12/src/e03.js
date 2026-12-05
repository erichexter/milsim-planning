// @page 04 · Event workspace
// E03 Permission denied: a player (or a leader) opens an organizer-only page. Says why, who to ask, where to go.
const b = board("E03 · No access to this page — desktop 1440", 2030, 0, 1440, 900);
pHeader(b, { user: ["VR", "VIPER"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 470, 150, 500, 420, { name: "no access card" });
iconTile(k, 32, 32, "lock", W.warn, "#2B2414", 52);
T(k, 32, 104, "Only organizers can open this page", { size: 22, weight: 700, color: W.fg, w: 436 });
T(k, 32, 142, "You are signed in as Dana Ruiz (VIPER), a Squad leader in OP: KESTREL RIDGE. Roster changes are made by the organizer or your faction leader.", { size: 14.5, color: W.muted, w: 436, lh: 1.5 });
T(k, 32, 230, "To change your squad, send a change request instead.", { size: 14.5, color: W.fg, w: 436, lh: 1.5 });
wBtn(k, 32, 280, "Request a change", { w: 190 }); wBtn(k, 234, 280, "Open the event", { kind: "ghost", w: 170 });
hr(k, 32, 344, 436); T(k, 32, 362, "Wrong account?", { size: 13.5, color: W.muted }); link(k, 140, 362, "Switch account", { size: 13.5 });
T(c, 470, 600, "Same page for a deleted or unknown event: \"This event does not exist or was deleted\" + Go to my events (no organizer name, so ids cannot be probed).", { size: 13, color: W.muted, w: 500, lh: 1.5 });
return b.name;
