# milsim-planning — Full App UX Walkthrough

> **Audience:** Potential users, event organizers, and anyone evaluating milsim-planning for their operation.  
> **What this is:** A complete walkthrough of every meaningful screen and flow, written from the perspective of a faction commander planning a milsim operation from scratch.

---

## Getting Started: Signing In

milsim-planning uses email and password authentication. Commanders and players each have their own accounts, set up by the event administrator. There's no social login — this is a role-based tool, not a public-facing app.

![Login page](screenshots/ux-walkthrough/01-login-page.png)

When you arrive, you enter your credentials and you're in. If you've forgotten your password, a "Forgot password" link sends a reset email. There's also a magic link option for passwordless entry.

---

## The Dashboard: Your Operational Overview

After logging in, you land on the dashboard — a summary of everything relevant to your current role. For a faction commander, this shows upcoming events, your assigned faction, and quick navigation to the sections you'll use most.

![Dashboard](screenshots/ux-walkthrough/02-dashboard.png)

The dashboard is aware of your role. A player sees a simplified view: briefing materials, their squad assignment, and the comms plan. A commander sees the full planning surface — hierarchy, radio channels, change requests. Same app, different scope.

---

## My Events: The Operations Log

The events list shows every operation you're participating in, past and upcoming. Each card displays the operation name, dates, location, and current status.

![Event list](screenshots/ux-walkthrough/03-event-list.png)

From here, you can open an event to view its full detail, or create a new one if you have commander privileges. Events move through a simple lifecycle: created → published → archived. Only published events are visible to players.

---

## Creating an Operation

New events start with the basics: a name, date range, location, and description. The name becomes the operation's identifier everywhere — on the briefing page, on the comms plan, and in the audit log.

The event creation dialog is intentionally minimal. You give it a name and you're in. Add dates, location, and a description when you have them — they're optional but useful for organizing multiple concurrent operations.

---

## Event Detail: The Commander's View

Opening an event shows the full planning surface. From the event detail page, a commander can navigate to every functional area: roster management, faction hierarchy, radio channels, the briefing, and maps.

![Event detail](screenshots/ux-walkthrough/04-event-detail.png)

The summary section shows current status at a glance: how many players are rostered, whether the briefing is published, what radio channels are configured, and whether the operation is published to players yet. It's a status board, not just a label.

---

## Building the Faction Hierarchy

Before you can assign frequencies to units, you need units. The hierarchy builder is where a commander creates the force structure for an event: platoons, squads, and the player assignments within them.

![Hierarchy builder](screenshots/ux-walkthrough/05-hierarchy-builder.png)

Platoons are the top level; squads belong to platoons. Drag-and-drop reordering isn't available yet, but units can be renamed inline. Once the hierarchy is set up, it's the backbone that ties together roster assignments, frequency planning, and the comms plan.

---

## The Roster View

The roster shows all players assigned to the event and where they fall in the hierarchy. Commanders can reassign players to different squads from this view, promote players to leadership roles, and import a bulk roster from CSV.

![Roster view](screenshots/ux-walkthrough/06-roster-view.png)

The CSV import is the most common way to populate a large event roster — paste in a spreadsheet from your sign-up form, review the validation results, and commit. It handles duplicate detection and role assignment in the same step.

---

## Radio Channel Planning

This is the core of milsim-planning's comms workflow. The radio channels page lets a commander define every communication channel for the operation and assign them to specific squads, with real-time validation against NATO frequency standards.

![Radio channels with assignments](screenshots/ux-walkthrough/07-radio-channels.png)

On the left, the channel list shows every defined channel: its name, scope (VHF or UHF), and the NATO frequency range it operates in. Adding a new channel takes two fields — a name and a scope — and the app enforces valid frequency ranges automatically.

---

## Assigning Frequencies to Units

Below the channel list, the assignments panel maps squads to specific frequencies within each channel. A commander selects a squad, picks a channel, and enters the frequency in MHz. The app validates in real time: the frequency must fall within the channel's NATO band and align to 25 kHz spacing.

![Frequency assignments panel](screenshots/ux-walkthrough/08-frequency-assignments.png)

The assignments panel is the comms plan in grid form. Every row is a squad; every column is a channel. Frequencies fill the cells. At a glance, the commander can see who's on what frequency and identify any gaps before the event starts.

---

## Conflict Detection

When two units are assigned the same frequency on overlapping channels, the app flags it immediately. The conflict appears as a warning in the assignments panel — the frequency cells that conflict are highlighted, and a summary at the top shows exactly which units are on a collision course.

![Conflict detection](screenshots/ux-walkthrough/10-conflict-detection.png)

The commander can resolve conflicts by reassigning one of the units to a different frequency, or override the conflict if the situation calls for it (some multi-faction exercises intentionally share command channels). Either path is available, but the conflict is never silently ignored.

---

## The Frequency Audit Log

Every change to the comms plan is recorded: who changed what, when, and what the previous value was. The audit log is how a commander reconstructs the planning history after an exercise, and how discrepancies get investigated.

![Frequency audit log](screenshots/ux-walkthrough/11-audit-log.png)

The log can be filtered by unit, making it practical for post-operation review ("what frequency was Bravo 2 on, and when did that change?"). Entries are timestamped and tied to the user who made the change.

---

## Exporting the Comms Plan to CSV

When the plan is finalized, the commander exports it to CSV. The export contains the full assignment grid: every squad, every channel, every frequency, and the conflict status of each assignment.

![Export CSV](screenshots/ux-walkthrough/12-export-csv.png)

The CSV is format-compatible with standard radio programming tools and can be distributed to all squad leaders before the event. It's the physical artifact that comes out of the planning session — the thing people print and laminate.

---

## What This App Is For

milsim-planning is for the people who run military simulation events at the organizational level — the commanders and ops officers who spend hours before an event making sure 50 people with radios can actually talk to each other without stepping on each other's frequencies. It gives the planning team a structured way to build the force hierarchy, define communication channels, assign frequencies with NATO-validated constraints, and catch conflicts before they become problems on the field. The export goes into the briefing packet; the audit log goes into the after-action review. Everything in between happens here.
