/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/objectiveState.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
// Shared objective-state palette + color↔name mapping (used by Editor + Gameplan so both agree).
//
// Objectives are POIs with `objective: true`. Their STATE is signaled by RECOLOR: each named state
// packs to a fixed 0x00RRGGBB color via the existing POI create / recolor path. These hex values are
// shared VERBATIM with iOS/Android — do not deviate.

export interface ObjectiveState { name: string; hex: string; color: number; }

export const OBJECTIVE_STATES: ObjectiveState[] = [
  { name: 'Neutral', hex: '#3B82F6', color: 0x3b82f6 },
  { name: 'Contested', hex: '#F59E0B', color: 0xf59e0b },
  { name: 'Secured', hex: '#22C55E', color: 0x22c55e },
  { name: 'Lost', hex: '#EF4444', color: 0xef4444 },
];

// Packed 0x00RRGGBB -> state name; unmatched color -> 'Custom'.
export function objectiveStateName(color: number): string {
  const c = color & 0xffffff;
  return OBJECTIVE_STATES.find((s) => s.color === c)?.name ?? 'Custom';
}

// --- APP-6-lite affiliation → ring/frame color -----------------------------------------------------
//
// A POI's affiliation (Gameplan.cs Affiliation) draws a colored RING around the marker; the leader's
// fill color still applies to the glyph interior. These hex values are shared VERBATIM with the mobile
// ports — do not deviate. Unknown = amber, Friendly = blue, Enemy = red, Neutral = green.
export type AffiliationName = 'Unknown' | 'Friendly' | 'Enemy' | 'Neutral';

export interface AffiliationDef { name: AffiliationName; hex: string; color: number; }

export const AFFILIATIONS: AffiliationDef[] = [
  { name: 'Unknown', hex: '#EAB308', color: 0xeab308 },
  { name: 'Friendly', hex: '#3B82F6', color: 0x3b82f6 },
  { name: 'Enemy', hex: '#EF4444', color: 0xef4444 },
  { name: 'Neutral', hex: '#22C55E', color: 0x22c55e },
];

// Affiliation name -> ring hex (defaults to Unknown/amber for an unrecognised value).
export function affiliationRingHex(name: string | null | undefined): string {
  return AFFILIATIONS.find((a) => a.name === name)?.hex ?? '#EAB308';
}

// Dark or white ink for a glyph/word drawn ON a packed 0x00RRGGBB fill, chosen by ACTUAL WCAG contrast ratio —
// not perceived brightness. The old brightness heuristic (shared verbatim across all three clients) picked the
// LOWER-contrast ink (white) on every objective state where black scores 2–4x better, defeating color-blind
// legibility. Keep identical to the iOS/Android WCAG fix so a leader comparing clients sees the same ink.
export function contrastingInk(color: number): string {
  const c = color & 0xffffff;
  const srgb = [(c >> 16) & 0xff, (c >> 8) & 0xff, c & 0xff].map((v) => v / 255);
  const lin = (u: number) => (u <= 0.03928 ? u / 12.92 : Math.pow((u + 0.055) / 1.055, 2.4));
  const relLum = (rgb: number[]) => 0.2126 * lin(rgb[0]) + 0.7152 * lin(rgb[1]) + 0.0722 * lin(rgb[2]);
  const ratio = (a: number, b: number) => (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
  const bg = relLum(srgb);
  const darkL = relLum([0.06, 0.06, 0.06]);
  return ratio(bg, darkL) >= ratio(bg, 1) ? '#0f0f0f' : '#ffffff';
}
