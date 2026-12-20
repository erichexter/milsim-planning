# M2 second review: R01 column sort and H01 platoon picker

Part of #1086. Reviewer: lane T, 2026-12-08. Master at `37d0d19`.

Lane E built #1337 (R01) and #1340 (H01), and lane E also wrote the M2 review (#1345). This is the
independent second read that #1345 asked for. I did not build either feature.

## Verdict

| Feature | Verdict | Blockers | Majors | Minors | Nits |
|---|---|---|---|---|---|
| R01 column sort (#1082, PR #1337) | PASS after the fix in this PR | 0 | 1 (pre-existing) | 1 | 1 |
| H01 platoon picker (#1081, PR #1340) | PASS | 0 | 0 | 2 | 3 |

The one real bug (R01-1) is fixed in this PR, with a test that fails without the fix.

## How I checked

- I read both issues, Review 2 Minor 24, the R01, R06 and H01 boards, the diffs and the tests.
- I ran `RosterListTests` before and after the fix (36 tests), then every `Roster` test (111 pass).
- I tested the database sort order in a throwaway `postgres:17-alpine` container, the same image as
  CI, dev and production.
- I read the four PR screenshots against the boards.
- I did not run Playwright. I did not use a real phone.

## R01 column sort (#1082)

### Acceptance criteria

| Criterion | Result | Evidence |
|---|---|---|
| Sort on every column; stable | PASS after R01-1 | `Every_column_sorts_both_ways_and_ties_keep_the_name_order` (12 cases). Each order ends on name, then row id. `The_sort_runs_over_the_whole_roster_and_not_one_page` pages 2 at a time and finds no skip and no repeat. |
| Tests: vitest; CI green | PASS | `RosterPage.test.tsx` "R01 column sort" (3 tests). CI on #1337 was green. |
| Screenshots at 1440 and 390 | PASS | `m0-screens/R01-1440.png` shows "PLAYER ↑". `R01-390.png` is the R06 phone list. |
| Copy matches the board; OPFOR; no internal labels | PASS | Column labels are the board's. No new copy. |

### Tries to break it

- **Ties:** two players on "Bravo-6" keep the name order in both directions. Tested.
- **Empty values:** no callsign, no team and "Not assigned" go last in both directions. Tested. Every
  write path trims a blank to null (`Trim`, `Blank`, `Clean`), so an empty string does not sort first.
- **Unit order:** "10th Plt" sorts after "2nd Plt", from the order the leader set. Tested.
- **Role order:** Owner (12), co-leader (11), platoon leader, squad leader, player. This matches the
  column, because the column and the sort use the same staff lookup.
- **Case:** FAILED. See R01-1.
- **Keyboard:** each header is a native `<button>`. The active header has `aria-sort`. The global
  `:focus-visible` ring applies. PASS.
- **390 px:** the phone list (R06) has no sort control. See R01-3.

### Access

- A plain player who sends `sort=email` gets the plain name order. The confirmed state stays hidden.
  `A_player_cannot_read_who_confirmed_from_the_email_sort` proves it, with the owner as the control.
- A squad leader sees no email sort button. Vitest covers it, with the other columns as the control.
- The other sort keys order by values that a player already sees in the row. The role rank uses the
  staff table, but the role column already prints "Faction leader" and "Co-leader" to every player.
- `staffView` on the server is `role >= CoLeader`. The page offers the email sort to `owner` and
  `coLeader`. They agree.

### Findings

**R01-1 (minor, fixed here): the sort puts lower-case text after Z.**
Postgres on Alpine compares text byte by byte. The `postgres:17-alpine` container reports `en_US.utf8`,
but `ORDER BY` gives `Bravo, Zulu, alpha, charlie`. A name pasted as "mike smith" goes below every
capital letter. The same is true for callsigns and teams. The old default name order had the same
fault, but #1337 now offers "A to Z" on every column.
Fix: each text key is compared with `lower()` in `RosterListService.Sorted`. The test is
`The_sort_does_not_put_lower_case_after_Z` (4 cases). Without the fix all 4 fail. With it all 4 pass.

**R01-2 (major, pre-existing, not from #1337): the roster shows only the first 50 rows.**
The API pages 50 rows by default. `RosterPage.tsx` never sends `page` and has no "Next page". The R01
board has "Showing 1–10 of 164 here; 50 per page in the app" and "Next page →". On the board's 164
players, 114 rows are visible only by search or by a reverse sort. The server sort is correct, so
the fix is UI only. I recommend a new M2 issue. It is out of scope for a review PR.

**R01-3 (minor): no sort on a phone.** R06 is a list, not a table, so it has no headers to tap. The R06
board has no sort either, so this matches the board. Note it for the beta log.

**R01-4 (nit):** the sort state is not in the URL. A reload or a shared link loses it.

## H01 platoon picker (#1081)

### Acceptance criteria

| Criterion | Result | Evidence |
|---|---|---|
| 10 platoons usable without sideways scroll | PASS | Playwright `H01: 10 platoons are usable without a sideways scroll, at 1440 and 390` checks `scrollWidth` at both widths, all 10 cards, and one card after a pick. |
| Tests: Playwright; CI green | PASS | The smoke test above. CI on #1340 was green at `86e4000`. |
| Screenshots at 1440 and 390 | PASS, with H01-1 | `H01-1440.png` shows 11 chips that wrap onto 3 lines. `H01-390.png` shows the select. |
| Copy matches the board; OPFOR; no internal labels | PASS | The board's "Scroll right: 3 more platoons" is replaced on purpose (Minor 24). New copy: "All platoons", "Show 10 players", "Hide players". No internal labels. |

### Tries to break it

- **10 platoons:** 11 chips at 1440 (3 lines); 11 options at 390. Tested.
- **30+ platoons:** the chips wrap. At 1440 about 5 fit on a line, so 31 chips take about 7 lines.
  Nothing scrolls sideways. "All platoons" stacks 30 cards. See H01-3.
- **Picked platoon deleted:** `focus` falls back to "All platoons". Read in code.
- **2 platoons:** no picker; the board's side-by-side layout stays. Tested.
- **Full squad:** collapses to its header and keeps the word "full". "Show 10 players" opens it, with
  `aria-expanded`. A squad with room has no toggle (the control). Tested.
- **Moves while one platoon shows:** "Move to" still lists every squad in every platoon. Tested.
  The desktop menu has `max-h-72` and scrolls, so 30 platoons do not overflow it.
- **Keyboard:** chips are buttons with `aria-pressed` inside a labelled `group`. The toggle is a
  button. The phone gets a native select. PASS.

### Access

- #1340 changes only `UnitsPage.tsx`. It adds no API call and no read path.
- `UnitsPage` shows the builder only to `owner` and `coLeader`. Everybody else gets `UnitsViewOnly`,
  which #1340 does not change.
- Every write in `HierarchyService` calls `access.RequireAsync(planId, PlanRole.CoLeader, ct)`. So a
  player cannot change units, with or without the picker.

### Findings

**H01-1 (minor): no screenshot shows a collapsed full squad.** At shot time the seed has no full squad,
so half of the feature has no picture. The vitest test covers it. Add a full squad to the shot seed.

**H01-2 (minor): a squad that a drop fills collapses at once.** The 10th player disappears from view
as the leader drops them. The header shows "full · 10/10", so the move is visible, but the row is
not. Consider keeping a squad open when the leader just filled it.

**H01-3 (nit): at 30 platoons the chips take about 7 lines above the cards.** Consider the select at
every width above about 12 platoons.

**H01-4 (nit): "All platoons 10" reads like a fill count.** The other chips show "9/30". Consider
"All 10 platoons".

**H01-5 (nit): the phone select uses 14 px text.** iOS Safari zooms in when a field under 16 px gets
focus. The move sheet uses the same 14 px, so this is an app-wide pattern.

## Left for #1086

- R01-2 needs an issue or Hex's OK to defer.
- I did not run Playwright locally or use a real phone.
