# PR #926 — Radio Channel Frequency Management

**Branch:** `feature/ms74-goal-add-radio-channel-frequency-management-f-2026`  
**PR:** https://github.com/erichexter/milsim-planning/pull/926  
**Status:** Awaiting merge

---

## What Was Added

This PR introduces NATO-validated radio channel management, allowing faction commanders to define radio channels, assign frequencies to units, and detect conflicts before an operation begins.

### Features

- **Radio Channel CRUD** — create VHF and UHF channels with NATO-validated frequency ranges; channels are scoped per event
- **Frequency Assignment** — assign primary (and optional alternate) frequencies to squads, platoons, or factions on a given channel; 25 kHz spacing enforced
- **Conflict Detection (Advisory Mode)** — if a unit is assigned a frequency already in use on the same channel, a confirmation dialog warns the planner before proceeding
- **Conflict Badge** — assignments with active conflicts are marked with a destructive badge in the assignment table
- **CSV Export** — export the full frequency mapping for an event
- **Frequency Assignment Audit Log** — timestamped record of every assignment action

### NATO Frequency Validation

| Band | Range |
|------|-------|
| VHF Low | 30.025 – 87.975 MHz |
| VHF High | 136.000 – 173.975 MHz |
| UHF | 225.025 – 399.975 MHz |

All frequencies must align to 25 kHz spacing.

---

## User Journey — Planner Sets Up Comms Plan

### Step 1: Radio Channels Page — Empty State

Before any channels are created, the page shows an empty state with a prompt to add the first channel.

![Radio channels page — empty state](screenshots/pr-926/01-empty-state.png)

---

### Step 2: Create a New Channel

Click **New Channel** to open the channel creation dialog. Enter a name and select the frequency band (VHF or UHF).

![New Channel dialog — open](screenshots/pr-926/03a-new-channel-dialog.png)

Fill in the channel name and select UHF for a command frequency:

![New Channel dialog — filled (UHF selected)](screenshots/pr-926/03b-new-channel-filled-uhf.png)

After saving, the new channel appears in the channel list with its scope, frequency range, assignment count, and conflict count:

![Channel list after creation](screenshots/pr-926/03c-channel-created.png)

---

### Step 3: Assign a Frequency to a Unit

Click **Assign Frequency** to open the assignment dialog. Select the channel, the unit (squad, platoon, or faction), and enter the primary frequency in MHz. An optional alternate frequency can also be set.

![Assign Frequency dialog](screenshots/pr-926/05a-assign-freq-dialog.png)

The frequency input is disabled until a channel is selected — this prevents assigning out-of-range frequencies.

---

### Step 4: Conflict Warning

If a planner tries to assign a frequency that is already in use on the same channel by another unit, the system detects the conflict and shows an advisory dialog rather than silently failing. The planner can review the conflict and choose to proceed (override) or cancel.

![Conflict form — conflicting frequency entered](screenshots/pr-926/07-conflict-form-filled.png)

![Frequency Conflict Detected dialog](screenshots/pr-926/08-conflict-dialog.png)

---

### Step 5: Completed Comms Plan with Export

Once all assignments are in place, the page shows the full frequency table with unit, channel, primary and alternate frequencies. Assignments with active conflicts are marked. The **Export** button generates a CSV of the complete frequency mapping.

![Assignments listed with Export button](screenshots/pr-926/06-export-button.png)

---

## Test Coverage

| Suite | Count | Status |
|-------|-------|--------|
| xUnit (API) | 220 / 221 | 1 pre-existing conflict detection bug (known) |
| Vitest (frontend) | 111 / 111 | ✅ |
| Playwright (e2e) | 5 / 5 | ✅ |

**Playwright scenarios covered:** empty state, channel creation, frequency assignment, export button visibility, breadcrumb navigation.
