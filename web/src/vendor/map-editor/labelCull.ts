/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/map/labelCull.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
// Screen-space label collision culling (#38) — the shared, device-measured spec, matched across the
// web / iOS / Android clients so a leader who says "hold building 4" is reading the SAME decluttered
// board on every device. At real building density (the Copperhead AO ships 135 structures) drawing a
// label per structure + per street stacks them into an unreadable slab; this places a bounded, non-
// overlapping subset instead.
//
// This module is deliberately PURE — no DOM, no maplibre — so it is unit-testable in isolation. The
// thin layer that projects lngLat→screen (map.project), builds the rects, runs {@link placeLabels} on
// every move/zoom/rebuild and toggles marker visibility lives in ./ao.ts (cullMapLabels).

export interface Rect { x: number; y: number; w: number; h: number; }

// Every label kind the cull knows about. `street` + `building` are TERRAIN (culled against a budget);
// `callsign` (beacons), `objective` (objective/POI tags), `zone` and `route` (axis/route names) labels
// are TACTICAL — culled against each other by priority, then survivors seed the terrain occupancy.
// Priority order (who wins a contested pixel): callsign > objective > zone > route (see TACTICAL_PRIORITY).
export type LabelKind = 'street' | 'building' | 'callsign' | 'objective' | 'zone' | 'route';

// Device-measured constants. DO NOT drift these per-client — three clients each picking their own
// numbers is how a leader ends up describing a map their squad cannot see.
export const LABEL_HEIGHT = 18;                       // px, ALL label kinds
export const LABEL_WIDTH: Record<LabelKind, number> = {
  street: 88, building: 80, callsign: 92, objective: 112, zone: 128, route: 100,
};
export const LABEL_PADDING = 6;                       // px inflate-on-all-sides when testing overlap
export const TERRAIN_BUDGET = 18;                     // max TERRAIN labels total (reserved not charged)
export const TACTICAL_BUDGET = 60;                    // max TACTICAL labels total (phone-tuned; clients scale by viewport)

// Tactical kinds in PRIORITY order (index 0 = highest). Feeds cullTactical's group ordering so a callsign
// beats an objective tag for a contested pixel, an objective beats a zone label, a zone beats a route name.
export const TACTICAL_PRIORITY: Extract<LabelKind, 'callsign' | 'objective' | 'zone' | 'route'>[] =
  ['callsign', 'objective', 'zone', 'route'];

/** A label's rect is CENTERED on its projected screen point: box = {x: cx-w/2, y: cy-h/2, w, h}. */
export function labelRect(kind: LabelKind, cx: number, cy: number): Rect {
  const w = LABEL_WIDTH[kind];
  const h = LABEL_HEIGHT;
  return { x: cx - w / 2, y: cy - h / 2, w, h };
}

function inflate(r: Rect, p: number): Rect {
  return { x: r.x - p, y: r.y - p, w: r.w + 2 * p, h: r.h + 2 * p };
}

/**
 * INCLUSIVE overlap test: boxes that merely TOUCH count as overlapping (<=/>= , not strict). Each box
 * is inflated by `padding` on all sides before the test, so kept boxes keep a gap between them.
 */
export function rectsOverlap(a: Rect, b: Rect, padding = LABEL_PADDING): boolean {
  const A = inflate(a, padding);
  const B = inflate(b, padding);
  return A.x <= B.x + B.w && B.x <= A.x + A.w && A.y <= B.y + B.h && B.y <= A.y + A.h;
}

export interface Candidate { id: string; cx: number; cy: number; }
export interface CandidatesByKind { building: Candidate[]; street: Candidate[]; }

/**
 * Decide which TERRAIN labels (building numbers + street names) to keep.
 *
 * @param reserved  tactical rects (member callsigns, objective/POI tags, zone labels) — ALWAYS shown;
 *                  they seed occupancy and terrain must avoid them, but do NOT count against `budget`.
 * @param candidatesByKind  terrain candidates in a STABLE first-come order (fcfs tie-break).
 * @param budget    max terrain labels total across kinds (default {@link TERRAIN_BUDGET} = 18).
 * @returns the set of kept candidate ids.
 *
 * Terrain is placed by ROUND ROBIN — one building candidate, then one street candidate, repeat — so
 * draining all of one kind first can never starve the other. A candidate is placed only if its
 * (padded) rect overlaps neither an already-placed nor a reserved rect. TWO SEPARATE counters: the
 * `occupancy` list (reserved + placed) that overlap is tested against, and `kept.size` (terrain only)
 * that the budget caps — so 30 callsigns in a firefight never strip every building number.
 */
export function placeLabels(
  reserved: Rect[],
  candidatesByKind: CandidatesByKind,
  budget = TERRAIN_BUDGET,
): Set<string> {
  const occupancy: Rect[] = reserved.slice();   // reserved rects are terrain-avoidance terrain
  const kept = new Set<string>();
  const building = candidatesByKind.building ?? [];
  const street = candidatesByKind.street ?? [];
  const queues: [Candidate[], LabelKind][] = [[building, 'building'], [street, 'street']];
  const idx = [0, 0];
  let turn = 0;
  while (kept.size < budget && (idx[0] < building.length || idx[1] < street.length)) {
    const [q, kind] = queues[turn];
    const i = idx[turn];
    if (i < q.length) {
      idx[turn] = i + 1;
      const c = q[i];
      const rect = labelRect(kind, c.cx, c.cy);
      if (!occupancy.some((o) => rectsOverlap(rect, o))) {
        occupancy.push(rect);
        kept.add(c.id);
      }
    }
    turn = turn === 0 ? 1 : 0;   // round robin — alternate kinds every step
  }
  return kept;
}

export interface TacticalCandidate { id: string; rect: Rect; }

/**
 * Greedy cull of TACTICAL labels (callsign > objective tag > zone > route) so they never pile onto each
 * other — the shared spec, matched to Android's LabelDeclutter (ref apps/android .../map/LabelDeclutter.kt
 * @6833176). Rules (identical across clients; only the budget number is client-tuned):
 *
 *  - `groups` are in PRIORITY order (0 highest). Placement is ROUND ROBIN, NOT drain-by-priority: each pass
 *    gives group 0 first refusal, then group 1, and so on. Priority decides who wins a CONTESTED pixel,
 *    never who gets any pixels at all — draining strictly by priority starves the lower groups.
 *  - TIE-BREAK is first-come, first-served in the caller's order within each group (stable across frames, so
 *    a label doesn't flicker as a neighbour wins the tie differently next camera-idle). No y/id sorting.
 *  - COLLISION is inclusive axis-aligned box overlap, inflated by `padding` on the test (never grow the
 *    stored box). Same 6 CSS px physical gap as terrain.
 *  - A LOSER's label is hidden by the caller; its marker/dot/pin stays tappable — nothing is truly lost.
 *
 * Returns the set of kept ids. The SURVIVORS' rects (not the full tactical list) become the reserved
 * occupancy for the subsequent terrain cull.
 */
export function cullTactical(groups: TacticalCandidate[][], budget: number, padding = LABEL_PADDING): Set<string> {
  const occupancy: Rect[] = [];
  const kept = new Set<string>();
  const cursor = groups.map(() => 0);
  let progressed = true;
  while (kept.size < budget && progressed) {
    progressed = false;
    for (let g = 0; g < groups.length && kept.size < budget; g++) {
      const group = groups[g];
      let i = cursor[g];
      while (i < group.length) {                      // advance past collisions to the first that fits
        const cand = group[i];
        i++;
        if (!occupancy.some((o) => rectsOverlap(cand.rect, o, padding))) {
          occupancy.push(cand.rect);
          kept.add(cand.id);
          progressed = true;
          break;
        }
      }
      cursor[g] = i;
    }
  }
  return kept;
}

export interface NamedSegment { id: string; name: string; length: number; }

/**
 * ONE label per street NAME (OSM emits many segment rows sharing a name). Keep the LONGEST segment for
 * a name; ties break first-come (stable). Result order is each name's first appearance, so the terrain
 * candidate order stays stable under small camera moves (no flicker).
 */
export function longestSegmentPerName<T extends NamedSegment>(segments: T[]): T[] {
  const best = new Map<string, T>();
  const order: string[] = [];
  for (const s of segments) {
    const cur = best.get(s.name);
    if (cur === undefined) { best.set(s.name, s); order.push(s.name); }
    else if (s.length > cur.length) best.set(s.name, s);   // strict > → fcfs keeps the first on a tie
  }
  return order.map((n) => best.get(n)!);
}
