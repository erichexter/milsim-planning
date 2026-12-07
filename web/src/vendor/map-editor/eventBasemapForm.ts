/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/map/eventBasemapForm.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
// Pure helpers for the Editor's Base layer panel (1.0.2 design review, boards W01–W04).
//
// The checks mirror the API's rules in services/FieldCoord.Api/AoConfigEndpoints.cs
// (TryValidateBasemap): the template is an absolute https URL of at most 2048 characters with {z}, {x}
// and {y}, optionally {s}, and no other {…} token; zooms are whole numbers 0–22 with min ≤ max; the
// name is at most 60 characters (blank becomes "Event map"); the attribution is at most 200; and the
// leader must confirm the imagery rights. Every value is trimmed first, as the server does. If the
// client passes a form, the server accepts it; the messages say what to do, not which rule failed.

export const URL_MAX = 2048;
export const NAME_MAX = 60;
export const ATTRIBUTION_MAX = 200;
export const ZOOM_MAX = 22;
/** The zoom Test URL asks for, clamped into the owner's range (REVIEW.md, base layer 4). */
export const PROBE_ZOOM = 15;

export interface BasemapForm { tileUrl: string; name: string; attribution: string; minZoom: string; maxZoom: string; }
export type BasemapField = 'tileUrl' | 'name' | 'attribution' | 'zoom' | 'attested';
export type BasemapErrors = Partial<Record<BasemapField, string[]>>;

/** Query parameters that carry a secret in common tile services (MapTiler key=, Mapbox access_token=, …). */
const KEY_PARAMS = new Set(['key', 'apikey', 'api_key', 'token', 'access_token']);

/** Whether the template carries a key in its query string, so every player in the event can read it. */
export function urlHasKey(url: string): boolean {
  const q = url.indexOf('?');
  if (q < 0) return false;
  return url.slice(q + 1).split(/[&#]/).some((pair) => {
    let name = pair.split('=')[0];
    try { name = decodeURIComponent(name); } catch { /* keep it raw */ }
    return KEY_PARAMS.has(name.trim().toLowerCase());
  });
}

/** A zoom field as an integer, or null when it is not a whole number. */
export function parseZoom(s: string): number | null {
  const t = s.trim();
  return /^\d+$/.test(t) ? Number(t) : null;
}

function joinTokens(tokens: string[]): string {
  return tokens.length === 1 ? tokens[0] : `${tokens.slice(0, -1).join(', ')} and ${tokens[tokens.length - 1]}`;
}

/** Problems with the tile URL, in the order a leader fixes them. Empty = the server accepts it. */
export function tileUrlErrors(raw: string): string[] {
  const url = raw.trim();
  if (!url) return ['Enter the tile URL of your map.'];
  const out: string[] = [];
  if (url.length > URL_MAX) out.push(`Use ${URL_MAX} characters or fewer.`);
  const probe = url.split('{z}').join('0').split('{x}').join('0').split('{y}').join('0').split('{s}').join('a');
  let parsed: URL | null = null;
  try { parsed = new URL(probe); } catch { parsed = null; }
  if (/^http:\/\//i.test(url)) out.push('Use https://. Phones block http map tiles.');
  else if (!parsed || parsed.protocol !== 'https:' || !parsed.hostname) out.push('Use a full address that starts with https://.');
  const missing = ['{z}', '{x}', '{y}'].filter((t) => !url.includes(t));
  if (missing.length) {
    out.push(`Add ${joinTokens(missing)}. The URL needs {z}, {x} and {y}, for example …/{z}/{x}/{y}.png`);
  }
  const unknown = Array.from(new Set(probe.match(/\{[^}]*\}?/g) ?? []));
  if (unknown.length) out.push(`Remove ${joinTokens(unknown)}. Only {z}, {x}, {y} and {s} are filled in.`);
  else if (probe.includes('}')) out.push('Remove the stray }. Only {z}, {x}, {y} and {s} are filled in.');
  return out;
}

/** Every problem in the form, by field. An empty object means Save will succeed (rules permitting). */
export function validateBasemapForm(f: BasemapForm, attested: boolean): BasemapErrors {
  const e: BasemapErrors = {};
  const url = tileUrlErrors(f.tileUrl);
  if (url.length) e.tileUrl = url;
  if (f.name.trim().length > NAME_MAX) e.name = [`Use ${NAME_MAX} characters or fewer.`];
  if (f.attribution.trim().length > ATTRIBUTION_MAX) e.attribution = [`Use ${ATTRIBUTION_MAX} characters or fewer.`];
  const lo = parseZoom(f.minZoom), hi = parseZoom(f.maxZoom);
  if (lo === null || hi === null || lo > ZOOM_MAX || hi > ZOOM_MAX) e.zoom = [`Use whole numbers from 0 to ${ZOOM_MAX}.`];
  else if (lo > hi) e.zoom = ['Min zoom must not be more than max zoom.'];
  if (!attested) e.attested = ['Confirm you have the rights to show this imagery.'];
  return e;
}

/** How many problems the form has (one per message), for the summary line. */
export function problemCount(e: BasemapErrors): number {
  return Object.values(e).reduce((n, list) => n + (list?.length ?? 0), 0);
}

/** The summary at the top of the panel when Save finds problems (board W03). */
export function summaryLine(n: number): string {
  return n === 1
    ? 'Not saved. Fix the problem below. Nothing changed for your players.'
    : `Not saved. Fix the ${n} problems below. Nothing changed for your players.`;
}

/** Slippy-map tile indexes for a point (Web Mercator, latitude clamped to ±85.0511°). */
export function tileAt(lat: number, lng: number, z: number): { x: number; y: number } {
  const n = 2 ** z;
  const la = Math.max(-85.05112878, Math.min(85.05112878, lat)) * Math.PI / 180;
  const x = Math.floor((lng + 180) / 360 * n);
  const y = Math.floor((1 - Math.asinh(Math.tan(la)) / Math.PI) / 2 * n);
  return { x: Math.min(n - 1, Math.max(0, x)), y: Math.min(n - 1, Math.max(0, y)) };
}

/** The Test URL zoom: 15, moved into the owner's range. */
export function probeZoom(minZoom: number, maxZoom: number): number {
  return Math.min(maxZoom, Math.max(minZoom, PROBE_ZOOM));
}

/** One tile URL of the template at a point: {s} becomes "a", as the first of the clients' subdomains. */
export function probeTileUrl(template: string, lat: number, lng: number, z: number): string {
  const { x, y } = tileAt(lat, lng, z);
  return template.trim().split('{z}').join(String(z)).split('{x}').join(String(x)).split('{y}').join(String(y)).split('{s}').join('a');
}

/** The center of a polygon ring's bounding box, as [lng, lat], or null without a ring. */
export function ringCenter(ring: [number, number][] | undefined | null): [number, number] | null {
  if (!ring?.length) return null;
  let w = Infinity, s = Infinity, e = -Infinity, n = -Infinity;
  for (const [lng, lat] of ring) { w = Math.min(w, lng); e = Math.max(e, lng); s = Math.min(s, lat); n = Math.max(n, lat); }
  return [(w + e) / 2, (s + n) / 2];
}
