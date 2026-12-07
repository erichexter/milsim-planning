/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/map/usng.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
import { forward as mgrsForward } from 'mgrs';

/**
 * US National Grid (USNG) reference for a lat/lon, e.g. "12R YA 33539 34230" — a deterministic MGRS-based
 * coordinate (NAD83/WGS84). Computed with the well-tested `mgrs` library, so web/iOS/Android all resolve
 * the SAME grid for a given point (USNG is a standard, not a heuristic). Gives a leader a callable grid for
 * any building/point. 5-digit precision = 1 m. Returns '' if the point can't be converted.
 *
 * Pure (mgrs only, no DOM/maplibre) so it is unit-testable in isolation.
 */
export function usngFor(lat: number, lon: number): string {
  try {
    const raw = mgrsForward([lon, lat], 5);            // e.g. "12RYA3353934230"
    const m = /^(\d{1,2}[C-X])([A-Z]{2})(\d+)$/.exec(raw);
    if (!m) return raw;
    const d = m[3], half = Math.floor(d.length / 2);
    return `${m[1]} ${m[2]} ${d.slice(0, half)} ${d.slice(half)}`;
  } catch {
    return '';
  }
}
