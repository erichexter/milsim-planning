// @page 03 · Organizer home + create event
// C03 Create event 3 of 4: players. How they join (sign-up link and/or CSV), dates, questions, approval.
const b = board("C03 · Create event 3 of 4: players — desktop 1440", 3080, 1100, 1440, 1100);
pHeader(b);
const c = G(b, "content", 0, 56, 1440, 1044, W.bg);
const X = 280;
T(c, X, 28, "New event · OP: KESTREL RIDGE (draft saved)", { size: 13, color: W.muted }); T(c, X, 48, "How players join", { size: 26, weight: 700, color: W.fg });
wizSteps(c, X, 100, ["Basics", "Sides", "Players", "Review"], 3, { w: 880 });
const k1 = card(c, X, 152, 880, 300, { name: "sign-up link" });
toggle(k1, 24, 22, true); T(k1, 80, 18, "Public sign-up link", { size: 16, weight: 700, color: W.fg }); T(k1, 80, 42, "Players open the link, sign in or make a BLUFOR account, pick a side and answer your questions.", { size: 13.5, color: W.muted, w: 760 });
wInput(k1, 80, 78, "Opens", { w: 220, value: "Now (when you publish)", suffix: "calendar" }); wInput(k1, 316, 78, "Closes", { w: 220, value: "Thu, Dec 10, 23:59", suffix: "calendar" });
wCheck(k1, 552, 110, true, "Waitlist when a faction is full", { w: 300 });
T(k1, 80, 168, "Questions", { size: 14, weight: 700, color: W.fg });
const qs = [["Name and callsign (always asked)", "Required", true], ["Club", "Optional", true], ["Ticket or order number", "Optional · for matching your ticket site", true], ["Waiver: I have read and accept the field waiver (link)", "Required", true], ["Emergency contact (name + phone)", "Required · organizers only", true]];
qs.forEach(([q, s, on], i) => { const qy = 196 + (i % 3) * 30; const qx = 80 + Math.floor(i / 3) * 400; wCheck(k1, qx, qy, on, q, { w: 380, disabled: i === 0 }); });
wInput(k1, 480, 250, "", { w: 360, value: "kestrelranch.example/waiver.pdf", h: 32, size: 13 });
const k2 = card(c, X, 468, 880, 120, { name: "csv import" });
toggle(k2, 24, 22, true); T(k2, 80, 18, "I will also import a CSV from my ticket site", { size: 16, weight: 700, color: W.fg });
T(k2, 80, 42, "Imported players get an invite email. When the same email signs up through the link, the two records join; nobody is added twice.", { size: 13.5, color: W.muted, w: 760, lh: 1.45 });
const k3 = card(c, X, 604, 880, 170, { name: "approval" });
T(k3, 24, 18, "Who gets a place?", { size: 16, weight: 700, color: W.fg });
radio(k3, 24, 56, true); T(k3, 56, 54, "Everyone who signs up (first come, until the cap)", { size: 14.5, color: W.fg });
radio(k3, 24, 90, false); T(k3, 56, 88, "I approve each sign-up", { size: 14.5, color: W.fg }); T(k3, 56, 110, "Use for invite-only events. Players see “Waiting for approval” until you decide.", { size: 13, color: W.muted, w: 760 });
note(c, X, 790, 880, "Payment and tickets stay on your ticket site (v1). Planning only records the ticket number you ask for.", "warn");
actionBar(b, 1100 - 72, "Back", [["Save draft", "ghost"], ["Next: review", "primary"]], { x: X });
return b.name;
