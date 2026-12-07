/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/map/ao.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
import maplibregl from './maplibre'; // PLANNING CHANGE: the CSP build, see maplibre.ts
import { usngFor } from '@erichexter/map-editor/map/usng'; // PLANNING CHANGE: from the package, same file
import type { GeoPolygon, GridConfig, GridLabelSize, Route, Zone, Structure, Street } from './api';

export { usngFor };
import {
  placeLabels, labelRect, longestSegmentPerName, cullTactical,
  TACTICAL_PRIORITY, TACTICAL_BUDGET, TERRAIN_BUDGET,
  type LabelKind, type Rect, type TacticalCandidate,
} from '@erichexter/map-editor/map/labelCull'; // PLANNING CHANGE: from the package, same file

// WEB-5 — AO map overlays shared by the Editor (authoring) and Gameplan (read-only render):
//   1. the play-area boundary  — a bright outline plus a dimmed shade over everything OUTSIDE it,
//   2. a configurable grid overlay — meter-spaced lines with per-cell labels ("A3").
//
// PROJECTION / METERS-ON-THE-GROUND (documented approximation)
// ------------------------------------------------------------
// At an airsoft AO's scale (a few km at most) we treat the ground as locally flat and use an
// equirectangular meters↔degrees conversion around a reference latitude:
//   metresPerDegLat ≈ 111320                         (near-constant)
//   metresPerDegLng ≈ 111320 · cos(refLat)           (shrinks toward the poles)
// refLat is the grid origin's latitude. Over an AO the error from ignoring Earth's curvature and the
// cos() varying across the site is well under a meter — far tighter than a 50–100 m grid cell needs.
// This is deliberately NOT a full geodesic/MGRS projection; see the Military-mode note below.

const M_PER_DEG_LAT = 111320;
const mPerDegLng = (refLat: number) => 111320 * Math.cos((refLat * Math.PI) / 180);

// Spreadsheet-style column letters: 0→A, 25→Z, 26→AA … Negative indices clamp to A (shouldn't occur
// once the extent is anchored to its own NW corner, but keeps labelling total).
export function colLetter(n: number): string {
  if (n < 0) return 'A';
  let s = '';
  n += 1;
  while (n > 0) { const r = (n - 1) % 26; s = String.fromCharCode(65 + r) + s; n = Math.floor((n - 1) / 26); }
  return s;
}

export function polygonBBox(poly: GeoPolygon): { west: number; south: number; east: number; north: number } | null {
  const ring = poly?.coordinates?.[0];
  if (!ring?.length) return null;
  let west = Infinity, south = Infinity, east = -Infinity, north = -Infinity;
  for (const [lng, lat] of ring) {
    west = Math.min(west, lng); east = Math.max(east, lng);
    south = Math.min(south, lat); north = Math.max(north, lat);
  }
  return { west, south, east, north };
}

// SW corner of a boundary — the default grid origin.
export function boundarySW(poly: GeoPolygon | null): [number, number] | null {
  const b = poly ? polygonBBox(poly) : null;
  return b ? [b.west, b.south] : null;
}

// A grid cell/edge label. `edge` marks Edge-placement margin labels ('top' = column letters along the top
// margin, 'left' = row numbers down the left margin) so the marker layer can inset the top row of labels
// clear of the map header / basemap switcher.
export interface GridLabel { lng: number; lat: number; text: string; edge?: 'top' | 'left'; corner?: boolean; }

export interface GridRender {
  lines: GeoJSON.FeatureCollection;             // line features for the overlay
  labels: GridLabel[];
  labelAt: (lng: number, lat: number) => string | null; // read any coordinate's cell (e.g. a POI's)
  truncated: boolean;                           // true if the extent was capped for performance
  labelSize: GridLabelSize;                     // resolved text size for the DOM label markers
}

const MAX_LINES = 400;   // guard against a tiny cell over a huge extent
const MAX_LABELS = 220;  // grid labels are DOM markers; keep the count sane

/**
 * Build the grid geometry + a coordinate→cell reader for a config.
 * @param cfg       grid config (mode/cellMeters/origin)
 * @param center    fallback origin + extent center when there is no boundary (map center)
 * @param boundary  when present, the grid extent is the boundary bbox; else a fixed span around center
 *
 * Grid LINES are phase-anchored to the origin (lines fall on origin + k·cell), so a given patch of
 * ground always sits in the same cell. Row/column LABELS are numbered relative to the rendered
 * extent's NW corner — column A leftmost, row 1 topmost (top→bottom) — which is the natural reading
 * order and stays stable because the extent is the (set-once) boundary.
 */
export function computeGrid(cfg: GridConfig, center: [number, number], boundary: GeoPolygon | null): GridRender | null {
  if (cfg.mode === 'None' || !cfg.cellMeters || cfg.cellMeters <= 0) return null;

  const originLng = cfg.originLonE7 != null ? cfg.originLonE7 / 1e7 : (boundarySW(boundary)?.[0] ?? center[0]);
  const originLat = cfg.originLatE7 != null ? cfg.originLatE7 / 1e7 : (boundarySW(boundary)?.[1] ?? center[1]);

  // Extent: boundary bbox, or a fixed 24-cell square around the center when there's no boundary.
  const bb = boundary ? polygonBBox(boundary) : null;
  const span = cfg.cellMeters * 12;
  const mLat = M_PER_DEG_LAT, mLng = mPerDegLng(originLat);
  const ext = bb ?? {
    west: center[0] - span / mLng, east: center[0] + span / mLng,
    south: center[1] - span / mLat, north: center[1] + span / mLat,
  };

  const cell = cfg.cellMeters;
  // Grid indices (phase-anchored to origin) spanning the extent, inclusive of the enclosing lines.
  const iW = Math.floor(((ext.west - originLng) * mLng) / cell);
  const iE = Math.ceil(((ext.east - originLng) * mLng) / cell);
  const jS = Math.floor(((ext.south - originLat) * mLat) / cell);
  const jN = Math.ceil(((ext.north - originLat) * mLat) / cell);

  const lngAt = (i: number) => originLng + (i * cell) / mLng;
  const latAt = (j: number) => originLat + (j * cell) / mLat;

  const truncated = (iE - iW) + (jN - jS) > MAX_LINES;
  const iEc = truncated ? Math.min(iE, iW + MAX_LINES) : iE;
  const jNc = truncated ? Math.min(jN, jS + MAX_LINES) : jN;

  const features: GeoJSON.Feature[] = [];
  for (let i = iW; i <= iEc; i++)
    features.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: [[lngAt(i), latAt(jS)], [lngAt(i), latAt(jNc)]] } });
  for (let j = jS; j <= jNc; j++)
    features.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: [[lngAt(iW), latAt(j)], [lngAt(iEc), latAt(j)]] } });

  // The two halves of a cell label, kept separate so Edge mode can place them along the margins.
  // Military is a basic pass only — true MGRS (UTM zone, 100 km grid-zone letters, easting/northing) is
  // genuinely involved and is deliberately NOT implemented here (see TODO(MGRS) below); this renders
  // MGRS-flavoured zero-padded easting/northing cell indices from the origin so the mode is usable.
  const isMil = cfg.mode === 'Military';
  // Column part: A,B,C… (Simple) or a zero-padded easting index (Military).
  const colPart = (colFromWest: number): string =>
    isMil ? String(colFromWest).padStart(2, '0') : colLetter(colFromWest);
  // Row part, counted from the top: 1,2,3… (Simple) or a zero-padded northing index (Military).
  const rowPart = (rowFromSouth: number): string => {
    const fromTop = (jNc - jS - 1) - rowFromSouth;
    return isMil ? String(fromTop).padStart(2, '0') : String(fromTop + 1);
  };
  // A full cell label = column part + row part (e.g. "B2" / "0103").
  const label = (colFromWest: number, rowFromSouth: number): string =>
    `${colPart(colFromWest)}${rowPart(rowFromSouth)}`;

  const placement = cfg.labelPlacement ?? 'Cell';
  const labels: GridRender['labels'] = [];

  if (placement === 'Edge') {
    // Chart/battleship layout: column labels across the TOP margin, row labels down the LEFT margin —
    // far fewer markers than one per cell, so a coarse step only bites on very large extents.
    const cols = iEc - iW, rows = jNc - jS;
    const colStep = cols > MAX_LABELS ? Math.ceil(cols / MAX_LABELS) : 1;
    const rowStep = rows > MAX_LABELS ? Math.ceil(rows / MAX_LABELS) : 1;
    for (let i = iW; i < iEc; i++) {
      if ((i - iW) % colStep !== 0) continue;
      labels.push({ lng: lngAt(i) + (cell / mLng) / 2, lat: latAt(jNc), text: colPart(i - iW), edge: 'top' });
    }
    for (let j = jS; j < jNc; j++) {
      if ((j - jS) % rowStep !== 0) continue;
      labels.push({ lng: lngAt(iW), lat: latAt(j) + (cell / mLat) / 2, text: rowPart(j - jS), edge: 'left' });
    }
  } else {
    // Cell = label centered in each cell; Corner = label in the cell's NW (top-left) corner.
    const cellCount = (iEc - iW) * (jNc - jS);
    const labelStep = cellCount > MAX_LABELS ? Math.ceil(cellCount / MAX_LABELS) : 1;
    let k = 0;
    for (let i = iW; i < iEc; i++) {
      for (let j = jS; j < jNc; j++, k++) {
        if (k % labelStep !== 0) continue;
        const lng = placement === 'Corner' ? lngAt(i) : lngAt(i) + (cell / mLng) / 2;
        const lat = placement === 'Corner' ? latAt(j + 1) : latAt(j) + (cell / mLat) / 2;
        // Corner labels anchor at the cell's NW intersection; flag them so the marker layer insets the
        // text DOWN-RIGHT into the cell interior instead of centering it on the crisscross.
        labels.push({ lng, lat, text: label(i - iW, j - jS), corner: placement === 'Corner' });
      }
    }
  }

  const labelAt = (lng: number, lat: number): string | null => {
    const i = Math.floor(((lng - originLng) * mLng) / cell);
    const j = Math.floor(((lat - originLat) * mLat) / cell);
    if (i < iW || i >= iEc || j < jS || j >= jNc) return null;
    return label(i - iW, j - jS);
  };

  return { lines: { type: 'FeatureCollection', features } as GeoJSON.FeatureCollection, labels, labelAt, truncated, labelSize: cfg.labelSize ?? 'Medium' };
}
// TODO(MGRS): implement true military-grid labels — UTM zone + 100 km grid-zone designators and
// easting/northing digits. Needs a UTM projection (or a small MGRS lib); scoped as a follow-up.

// ---------------------------------------------------------------- MapLibre layers

const BOUNDARY_SRC = 'ao-boundary';
const OUTSIDE_SRC = 'ao-outside';
const GRID_SRC = 'ao-grid';
const WORLD_RING: number[][] = [[-180, -85], [180, -85], [180, 85], [-180, 85], [-180, -85]];

const removeLayer = (m: maplibregl.Map, id: string) => { if (m.getLayer(id)) m.removeLayer(id); };
const removeSource = (m: maplibregl.Map, id: string) => { if (m.getSource(id)) m.removeSource(id); };

/** Add/update/remove the boundary outline + out-of-play shade. Safe to call repeatedly. */
export function setBoundaryLayers(m: maplibregl.Map, boundary: GeoPolygon | null): void {
  removeLayer(m, 'ao-outside-fill');
  removeLayer(m, 'ao-boundary-line');
  removeSource(m, OUTSIDE_SRC);
  removeSource(m, BOUNDARY_SRC);
  if (!boundary?.coordinates?.[0]?.length) return;

  // Outside shade: a world-covering polygon with the play area punched out as a hole.
  const outside: GeoPolygon = { type: 'Polygon', coordinates: [WORLD_RING, boundary.coordinates[0]] };
  m.addSource(OUTSIDE_SRC, { type: 'geojson', data: { type: 'Feature', properties: {}, geometry: outside } });
  m.addLayer({ id: 'ao-outside-fill', type: 'fill', source: OUTSIDE_SRC, paint: { 'fill-color': '#0b0d12', 'fill-opacity': 0.55 } });

  m.addSource(BOUNDARY_SRC, { type: 'geojson', data: { type: 'Feature', properties: {}, geometry: boundary } });
  m.addLayer({ id: 'ao-boundary-line', type: 'line', source: BOUNDARY_SRC, paint: { 'line-color': '#ffd23d', 'line-width': 3 } });
}

/** Add/update/remove the grid line overlay. Labels are handled separately (DOM markers). */
export function setGridLayers(
  m: maplibregl.Map,
  lines: GeoJSON.FeatureCollection | null,
  style?: { widthPx?: number; opacityPct?: number; colorHex?: string },
): void {
  removeLayer(m, 'ao-grid-line');
  removeSource(m, GRID_SRC);
  if (!lines) return;
  // Leader-authored line style (WEB-5). Defaults match the server's (2px / 55%) — bolder than the old
  // hardcoded 1px / 35% the "too thin on most maps" grid came from. Clamp defensively. Color rides here
  // in the initial paint (not a follow-up setPaintProperty) so it applies on the same path as width/opacity.
  const widthPx = Math.min(8, Math.max(1, style?.widthPx ?? 2));
  const opacity = Math.min(1, Math.max(0, (style?.opacityPct ?? 55) / 100));
  const colorHex = style?.colorHex ?? '#ffffff';
  m.addSource(GRID_SRC, { type: 'geojson', data: lines });
  m.addLayer({ id: 'ao-grid-line', type: 'line', source: GRID_SRC, paint: { 'line-color': colorHex, 'line-opacity': opacity, 'line-width': widthPx } });
  // Keep the per-device opacity panel's base (#28) in sync so its slider SCALES the leader-set opacity
  // rather than the stale 0.35 default — otherwise applyLayerPanel would overwrite our paint on next apply.
  const gt = GL_TARGETS.grid; if (gt && gt[0]) gt[0].base = opacity;
}

// ---------------------------------------------------------------- movement routes

const ROUTES_SRC = 'routes';
const hexColor = (packed: number) => '#' + (packed & 0xffffff).toString(16).padStart(6, '0');

/** Initial bearing (deg, clockwise from north) from point a→b, for pointing the direction arrowhead. */
function bearing(a: [number, number], b: [number, number]): number {
  const toRad = (d: number) => (d * Math.PI) / 180;
  const φ1 = toRad(a[1]), φ2 = toRad(b[1]), Δλ = toRad(b[0] - a[0]);
  const y = Math.sin(Δλ) * Math.cos(φ2);
  const x = Math.cos(φ1) * Math.sin(φ2) - Math.sin(φ1) * Math.cos(φ2) * Math.cos(Δλ);
  return (Math.atan2(y, x) * 180) / Math.PI;
}

const routeCoords = (r: Route): [number, number][] =>
  (r.points ?? []).map((p) => [p.lonE7 / 1e7, p.latE7 / 1e7] as [number, number]);

/**
 * Add/update/remove the movement-route polylines. Each route is one LineString feature colored by its
 * own packed color (`line-color: ['get','color']`). Labels + the direction arrowhead are DOM markers
 * (see {@link RouteMarkers}), matching the grid-label approach — raster basemaps carry no glyph font, so
 * a symbol layer's text/arrow won't render. Safe to call repeatedly.
 */
export function setRouteLayers(m: maplibregl.Map, routes: Route[]): void {
  removeLayer(m, 'routes-line');
  removeSource(m, ROUTES_SRC);
  const drawable = (routes ?? []).filter((r) => (r.points?.length ?? 0) >= 2);
  if (!drawable.length) return;

  const features: GeoJSON.Feature[] = drawable.map((r) => ({
    type: 'Feature',
    properties: { color: hexColor(r.color) },
    geometry: { type: 'LineString', coordinates: routeCoords(r) },
  }));
  m.addSource(ROUTES_SRC, { type: 'geojson', data: { type: 'FeatureCollection', features } });
  m.addLayer({
    id: 'routes-line', type: 'line', source: ROUTES_SRC,
    layout: { 'line-cap': 'round', 'line-join': 'round' },
    paint: { 'line-color': ['get', 'color'], 'line-width': 3, 'line-opacity': 0.9 },
  });
}

/**
 * Manages a route's DOM markers: a label near the midpoint and a direction arrowhead at the end vertex,
 * rotated to the final segment's bearing (map-aligned). DOM markers rather than a symbol layer for the
 * same reason as the grid labels — the raster styles have no glyph font.
 */
/** A labeled route's ground anchor (its midpoint vertex), for building its reserved cull rect. Mirrors
 * {@link zoneLabelAnchor}; returns null for an unlabelled or degenerate route. */
export function routeLabelAnchor(r: Route): [number, number] | null {
  if (!r.label) return null;
  const coords = routeCoords(r);
  if (coords.length < 2) return null;
  return coords[Math.floor((coords.length - 1) / 2)] as [number, number];
}

export class RouteMarkers {
  private markers: maplibregl.Marker[] = [];
  // route id -> its label element, so #38's tactical cull can hide a losing route/axis name (the arrow
  // marker stays). See {@link cullMapLabels} + Gameplan's runCull.
  private labels = new Map<string, HTMLElement>();
  // ground anchor (midpoint vertex) + id of each labeled route, for building the reserved cull rects.
  private anchors: { id: string; lngLat: [number, number] }[] = [];
  render(m: maplibregl.Map, routes: Route[]): void {
    this.clear();
    for (const r of routes ?? []) {
      const coords = routeCoords(r);
      if (coords.length < 2) continue;
      const color = hexColor(r.color);
      const end = coords[coords.length - 1];
      const prev = coords[coords.length - 2];

      // Direction arrowhead at the end, pointing along the final segment.
      const arrow = document.createElement('div');
      arrow.className = 'route-arrow';
      arrow.style.borderBottomColor = color;
      this.markers.push(
        new maplibregl.Marker({ element: arrow, rotation: bearing(prev, end), rotationAlignment: 'map' })
          .setLngLat(end).addTo(m),
      );

      // Label at the route's midpoint vertex.
      if (r.label) {
        const mid = coords[Math.floor((coords.length - 1) / 2)] as [number, number];
        const lbl = document.createElement('div');
        lbl.className = 'route-label';
        lbl.textContent = r.label;
        lbl.style.borderColor = color;
        this.labels.set(String(r.wireId), lbl);
        this.anchors.push({ id: String(r.wireId), lngLat: mid });
        this.markers.push(new maplibregl.Marker({ element: lbl }).setLngLat(mid).addTo(m));
      }
    }
  }
  /** #38: the ground anchor + id of each labeled route (midpoint vertex), for the tactical cull rects. */
  labelAnchors(): { id: string; lngLat: [number, number] }[] { return this.anchors.slice(); }
  /** #38: show/hide a route's label by id (loser of the tactical cull); the arrow marker is unaffected. */
  setLabelVisible(id: string, visible: boolean): void {
    const el = this.labels.get(id);
    if (el) el.style.visibility = visible ? '' : 'hidden';
  }
  clear(): void { for (const mk of this.markers) mk.remove(); this.markers = []; this.labels.clear(); this.anchors = []; }
}

// ---------------------------------------------------------------- out-of-play / tactical zones

const ZONES_SRC = 'zones';

// A zone's geometry may be authored as a bare Polygon or as a Feature wrapping one (the backend stores
// whatever the editor sent verbatim); normalize to the Polygon geometry for rendering.
function zonePolygon(z: Zone): GeoPolygon | null {
  const p = z.polygon as unknown as { type?: string; geometry?: GeoPolygon; coordinates?: number[][][] };
  if (p?.type === 'Feature' && p.geometry?.type === 'Polygon') return p.geometry;
  if (p?.type === 'Polygon' && p.coordinates?.[0]?.length) return z.polygon;
  return null;
}

// Anchor a zone label at the TOP-CENTER of the zone (its bbox north edge, mid longitude) rather than the
// centroid: objective/POI markers cluster in the zone interior (placed at objective points, near the
// middle), so a centroid label sits UNDER that cluster and is occluded. Bottom-anchored just above the top
// edge keeps it legible and out of the marker pile. UAT fix (staging-zone label occluded).
function zoneLabelTopCenter(poly: GeoPolygon): [number, number] | null {
  const b = polygonBBox(poly);
  if (!b) return null;
  return [(b.west + b.east) / 2, b.north];
}

/** A labeled zone's ground anchor (top-center), for building its reserved cull rect. */
export function zoneLabelAnchor(z: Zone): [number, number] | null {
  if (!z.label) return null;
  const poly = zonePolygon(z);
  return poly ? zoneLabelTopCenter(poly) : null;
}

/**
 * Add/update/remove the zone fill + outline layers. Each zone is one Polygon feature filled with its own
 * packed color + opacity (`fill-color`/`fill-opacity` data-driven from feature properties) and outlined in
 * the same color. Labels are DOM markers (see {@link ZoneMarkers}), matching the grid/route approach —
 * raster basemaps carry no glyph font, so a symbol layer's text won't render. Safe to call repeatedly
 * (remove-then-add, like setBoundaryLayers/setRouteLayers).
 */
export function setZoneLayers(m: maplibregl.Map, zones: Zone[]): void {
  removeLayer(m, 'zones-outline');
  removeLayer(m, 'zones-fill');
  removeSource(m, ZONES_SRC);

  const features: GeoJSON.Feature[] = [];
  for (const z of zones ?? []) {
    const poly = zonePolygon(z);
    if (!poly) continue;
    features.push({
      type: 'Feature',
      properties: { color: hexColor(z.fillColorRgb), opacity: Math.min(Math.max((z.fillOpacityPct ?? 25) / 100, 0), 1) },
      geometry: poly,
    });
  }
  if (!features.length) return;

  m.addSource(ZONES_SRC, { type: 'geojson', data: { type: 'FeatureCollection', features } });
  m.addLayer({
    id: 'zones-fill', type: 'fill', source: ZONES_SRC,
    paint: { 'fill-color': ['get', 'color'], 'fill-opacity': ['get', 'opacity'] },
  });
  m.addLayer({
    id: 'zones-outline', type: 'line', source: ZONES_SRC,
    layout: { 'line-join': 'round' },
    paint: { 'line-color': ['get', 'color'], 'line-width': 2, 'line-opacity': 0.9 },
  });
}

/**
 * Manages a zone's label DOM markers — one label at each zone's polygon centroid. DOM markers rather than
 * a symbol layer for the same reason as the grid/route labels: the raster styles have no glyph font.
 */
export class ZoneMarkers {
  private markers: maplibregl.Marker[] = [];
  // zone id -> its label element, so #38's tactical cull can hide a losing zone label (the zone fill/
  // outline GL layer is unaffected). See {@link cullMapLabels} + Gameplan's runCull.
  private labels = new Map<string, HTMLElement>();
  render(m: maplibregl.Map, zones: Zone[]): void {
    this.clear();
    for (const z of zones ?? []) {
      if (!z.label) continue;
      const poly = zonePolygon(z);
      const c = poly ? zoneLabelTopCenter(poly) : null;
      if (!c) continue;
      const el = document.createElement('div');
      el.className = 'zone-label';
      el.textContent = z.label;
      el.style.borderColor = hexColor(z.fillColorRgb);
      this.labels.set(z.id, el);
      // Bottom-anchored just above the zone's top edge, clear of the objective marker cluster inside it.
      this.markers.push(new maplibregl.Marker({ element: el, anchor: 'bottom', offset: [0, -6] }).setLngLat(c).addTo(m));
    }
  }
  /** #38: show/hide a zone's label by id (loser of the tactical cull); the fill/outline layer is unaffected. */
  setLabelVisible(id: string, visible: boolean): void {
    const el = this.labels.get(id);
    if (el) el.style.visibility = visible ? '' : 'hidden';
  }
  clear(): void { for (const mk of this.markers) mk.remove(); this.markers = []; this.labels.clear(); }
}

/**
 * Manages the grid's cell-label DOM markers (the raster basemaps carry no glyphs, so a symbol layer's
 * text won't render — HTML markers keep it self-contained and offline-friendly).
 */
// Pixel inset pushing the top-margin (Edge-placement) column letters DOWN, clear of the map header /
// basemap switcher overlay that hugs the top-left of the map — otherwise they clip under it.
const TOP_EDGE_INSET_PX = 40;
// Corner-placed cell labels sit at the cell's NW intersection; inset them a few px DOWN-RIGHT so they read
// just inside the cell they label rather than straddling the crisscross (mirrors the iOS Corner-label fix).
const CELL_CORNER_INSET_PX = 3;

export class GridLabelMarkers {
  private markers: maplibregl.Marker[] = [];
  // size drives a modifier class (grid-label--sm/md/lg) so the text scales with the grid config.
  render(m: maplibregl.Map, labels: GridLabel[], size: GridLabelSize = 'Medium', color: 'white' | 'black' = 'white'): void {
    this.clear();
    const sizeClass = size === 'Small' ? 'grid-label--sm' : size === 'Large' ? 'grid-label--lg' : 'grid-label--md';
    // Match the leader-set line color; the text-shadow flips to the opposite so labels stay legible either way.
    const c = color === 'black' ? '#000000' : '#ffffff';
    const shadow = color === 'black' ? '0 0 2px #fff, 0 0 2px #fff' : '0 0 2px #000, 0 0 2px #000';
    for (const l of labels) {
      const el = document.createElement('div');
      el.className = `grid-label ${sizeClass}`;
      el.style.color = c;
      el.style.textShadow = shadow;
      el.textContent = l.text;
      // Top-edge column letters hang below their anchor with a header inset so they don't clip under the
      // basemap switcher / map header; all other labels stay centered on their point.
      const marker = l.edge === 'top'
        ? new maplibregl.Marker({ element: el, anchor: 'top', offset: [0, TOP_EDGE_INSET_PX] })
        : l.corner
        // Anchor the label's top-left at the NW corner + a small inset, so it hangs down-right into the
        // cell it labels rather than centering on the intersection.
        ? new maplibregl.Marker({ element: el, anchor: 'top-left', offset: [CELL_CORNER_INSET_PX, CELL_CORNER_INSET_PX] })
        : new maplibregl.Marker({ element: el });
      this.markers.push(marker.setLngLat([l.lng, l.lat]).addTo(m));
    }
  }
  clear(): void { for (const mk of this.markers) mk.remove(); this.markers = []; }
}

// ---------------------------------------------------------------- #27 structures (buildings)

const STRUCT_SRC = 'structures';

/**
 * Add/update/remove the structure FOOTPRINT outlines (faint polygon outlines for structures that carry a
 * footprint — e.g. OSM-imported buildings). The numbered badge itself is a DOM marker (see
 * {@link StructureMarkers}), matching the grid/route/zone approach — raster basemaps carry no glyph font.
 * Rendered BENEATH objectives/beacons (which are DOM markers, always above GL layers). Safe to call
 * repeatedly (remove-then-add, like setZoneLayers).
 */
export function setStructureLayers(m: maplibregl.Map, structures: Structure[]): void {
  removeLayer(m, 'structures-outline');
  removeSource(m, STRUCT_SRC);
  const feats: GeoJSON.Feature[] = (structures ?? [])
    .filter((s) => s.footprint?.coordinates?.[0]?.length)
    .map((s) => ({ type: 'Feature', properties: {}, geometry: s.footprint as GeoPolygon }));
  if (!feats.length) return;
  m.addSource(STRUCT_SRC, { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'structures-outline', type: 'line', source: STRUCT_SRC, paint: { 'line-color': '#cbd5e1', 'line-width': 1.5, 'line-opacity': 0.5 } });
}

/**
 * Manages a structure's numbered-badge DOM markers — a small badge showing the structure `number` with the
 * `label` as a tooltip + secondary text. DOM markers rather than a symbol layer for the same reason as the
 * grid/route/zone labels: the raster styles have no glyph font. Badges sit UNDER beacons/POIs (zIndex 0).
 */
export class StructureMarkers {
  private markers: maplibregl.Marker[] = [];
  // Cull entries: the building-number badge is TERRAIN, so {@link cullMapLabels} projects each anchor
  // and toggles the element's visibility to keep the AO overview from stacking into a slab.
  private entries: LabelEntry[] = [];
  render(m: maplibregl.Map, structures: Structure[]): void {
    this.clear();
    for (const s of structures ?? []) {
      const el = document.createElement('div');
      el.className = 'structure-badge';
      el.style.zIndex = '0';   // beneath beacons (1) / POIs (2) / objectives (3)
      const num = document.createElement('span'); num.className = 'sb-num'; num.textContent = String(s.number);
      el.appendChild(num);
      if (s.label) {
        const lbl = document.createElement('div'); lbl.className = 'structure-label'; lbl.textContent = s.label;
        el.appendChild(lbl);
      }
      const lngLat: [number, number] = [s.lonE7 / 1e7, s.latE7 / 1e7];
      // USNG grid ref for this building — desktop hover shows it in the tooltip; tap/click opens a popup so
      // a leader can read/call the grid on mobile too (no clutter added to the culled label board).
      const usng = usngFor(s.latE7 / 1e7, s.lonE7 / 1e7);
      el.title = s.label ? `${s.label} · ${usng}` : (usng ? `Grid ${usng}` : `Building ${s.number}`);
      el.style.cursor = 'pointer';
      el.addEventListener('click', (ev) => {
        ev.stopPropagation();
        const body = document.createElement('div'); body.className = 'struct-popup';
        const h = document.createElement('b'); h.textContent = s.label ? `Building ${s.number} · ${s.label}` : `Building ${s.number}`;
        body.appendChild(h);
        if (usng) {
          const g = document.createElement('div'); g.className = 'struct-popup-usng'; g.textContent = usng;
          body.appendChild(g);
        }
        new maplibregl.Popup({ offset: 14, closeButton: true, className: 'struct-popup-wrap' })
          .setLngLat(lngLat).setDOMContent(body).addTo(m);
      });
      this.markers.push(new maplibregl.Marker({ element: el }).setLngLat(lngLat).addTo(m));
      this.entries.push({ id: `struct:${s.id}`, lngLat, el });
    }
  }
  cullEntries(): LabelEntry[] { return this.entries; }
  clear(): void { for (const mk of this.markers) mk.remove(); this.markers = []; this.entries = []; }
}

// ---------------------------------------------------------------- #27 streets (roads)

const STREETS_SRC = 'streets';

/**
 * Add/update/remove the street polylines (a LineString per street). The street NAME is a DOM marker (see
 * {@link StreetMarkers}). Rendered BENEATH objectives/beacons. Safe to call repeatedly.
 */
export function setStreetLayers(m: maplibregl.Map, streets: Street[]): void {
  removeLayer(m, 'streets-line');
  removeSource(m, STREETS_SRC);
  const feats: GeoJSON.Feature[] = (streets ?? [])
    .filter((s) => (s.geometry?.coordinates?.length ?? 0) >= 2)
    .map((s) => ({ type: 'Feature', properties: {}, geometry: s.geometry }));
  if (!feats.length) return;
  m.addSource(STREETS_SRC, { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'streets-line', type: 'line', source: STREETS_SRC, layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': '#e5b769', 'line-width': 2, 'line-opacity': 0.9 } });
}

/**
 * Manages a street's name-label DOM markers — one label near each street's midpoint vertex. DOM markers for
 * the same reason as the grid/route/zone labels (raster styles have no glyph font). Under beacons/POIs.
 */
// Polyline length (meters, equirectangular approx — enough to rank same-named OSM segments).
function polylineLengthM(coords: number[][]): number {
  let len = 0;
  for (let i = 1; i < coords.length; i++) {
    const [lng1, lat1] = coords[i - 1], [lng2, lat2] = coords[i];
    const dY = (lat2 - lat1) * M_PER_DEG_LAT;
    const dX = (lng2 - lng1) * mPerDegLng((lat1 + lat2) / 2);
    len += Math.hypot(dX, dY);
  }
  return len;
}

// ONE label per street NAME (OSM emits many segment rows sharing a name) — keep the LONGEST segment,
// labeled at its midpoint vertex. Exported for the render path; the pure pick lives in labelCull.
export function dedupeStreetsByName(streets: Street[]): Street[] {
  const drawable = (streets ?? []).filter((s) => (s.geometry?.coordinates?.length ?? 0) >= 2 && !!s.name);
  const chosen = longestSegmentPerName(
    drawable.map((s) => ({ id: s.id, name: s.name, length: polylineLengthM(s.geometry.coordinates) })),
  );
  const byId = new Map(drawable.map((s) => [s.id, s]));
  return chosen.map((c) => byId.get(c.id)!);
}

export class StreetMarkers {
  private markers: maplibregl.Marker[] = [];
  private entries: LabelEntry[] = [];
  render(m: maplibregl.Map, streets: Street[]): void {
    this.clear();
    for (const s of dedupeStreetsByName(streets)) {
      const coords = s.geometry.coordinates;
      const mid = coords[Math.floor((coords.length - 1) / 2)];
      const el = document.createElement('div');
      el.className = 'street-label'; el.textContent = s.name; el.style.zIndex = '0';
      const lngLat: [number, number] = [mid[0], mid[1]];
      this.markers.push(new maplibregl.Marker({ element: el }).setLngLat(lngLat).addTo(m));
      this.entries.push({ id: `street:${s.id}`, lngLat, el });
    }
  }
  cullEntries(): LabelEntry[] { return this.entries; }
  clear(): void { for (const mk of this.markers) mk.remove(); this.markers = []; this.entries = []; }
}

// ---------------------------------------------------------------- #38 label collision cull

/** A DOM label the cull can move/hide: its stable id, its ground anchor, and its element. */
export interface LabelEntry { id: string; lngLat: [number, number]; el: HTMLElement; }
/** A reserved (tactical) label: a STABLE id (so the caller can hide the loser's label), ground anchor +
 * kind. Kinds callsign/objective/zone/route are culled by priority; survivors seed terrain occupancy. */
export interface ReservedLabel { id: string; lngLat: [number, number]; kind: LabelKind; }

// Phone viewport the shared budgets were measured on (402×874 CSS px). A larger web canvas fits more
// labels, so both budgets scale by the viewport-area ratio (clamped to a sane floor).
const PHONE_VIEWPORT_AREA = 402 * 874;
function scaledBudgets(m: maplibregl.Map): { tactical: number; terrain: number } {
  const c = m.getContainer();
  const area = Math.max(1, c.clientWidth * c.clientHeight);
  const ratio = area / PHONE_VIEWPORT_AREA;
  // Terrain (building numbers + street names) scales with ZOOM, not just viewport. At AO-fit only a sparse,
  // collision-culled set shows (so the numbers don't stack into a slab); as you zoom into a neighborhood the
  // budget climbs so effectively every in-view building number reveals — collision is then the only limiter.
  // This makes labels reveal/hide MONOTONICALLY as you zoom, instead of a fixed ~18 churning between
  // buildings (the reported "numbers disappear / jump / stack on zoom"). Base ~z14 = AO overview.
  const zoomFactor = Math.max(1, 2 ** (m.getZoom() - 14));
  return {
    tactical: Math.max(20, Math.round(TACTICAL_BUDGET * ratio)),
    terrain: Math.min(400, Math.max(8, Math.round(TERRAIN_BUDGET * ratio * zoomFactor))),
  };
}

/**
 * Screen-space label collision cull (#38). TWO stages, matched to the Android/iOS spec:
 *  1. TACTICAL cull — callsigns, objective tags, zone + route labels are culled AGAINST EACH OTHER by
 *     priority ({@link cullTactical}) so they never pile up (the reported web overlap). Losers are hidden
 *     by the caller (their marker/dot stays tappable); only the SURVIVORS' rects seed occupancy.
 *  2. TERRAIN cull — building numbers + street names are placed ({@link placeLabels}) around the surviving
 *     tactical rects against a budget.
 * Projects each anchor via `map.project`, toggles terrain marker visibility here, and RETURNS the kept
 * tactical id set so the caller can hide the tactical losers via their own registries. Uses `visibility`
 * (not `display`) so it never fights the layer panel. Re-run on every move/zoom + after any marker rebuild.
 */
export function cullMapLabels(
  m: maplibregl.Map,
  structureMarkers: StructureMarkers,
  streetMarkers: StreetMarkers,
  reserved: ReservedLabel[],
): Set<string> {
  const { tactical, terrain } = scaledBudgets(m);

  // Stage 1: tactical cull, grouped in priority order (callsign > objective > zone > route).
  const groups: TacticalCandidate[][] = TACTICAL_PRIORITY.map((kind) =>
    reserved
      .filter((r) => r.kind === kind)
      .map((r) => {
        const p = m.project(r.lngLat);
        return { id: r.id, rect: labelRect(r.kind, p.x, p.y) };
      }),
  );
  const keptTactical = cullTactical(groups, tactical);
  // Only the SURVIVING tactical rects become terrain-avoidance occupancy.
  const reservedRects: Rect[] = groups
    .flat()
    .filter((c) => keptTactical.has(c.id))
    .map((c) => c.rect);

  // Stage 2: terrain cull around the surviving tactical rects.
  const toCandidates = (entries: LabelEntry[]) => entries.map((e) => {
    const p = m.project(e.lngLat);
    return { id: e.id, cx: p.x, cy: p.y };
  });
  const building = structureMarkers.cullEntries();
  const street = streetMarkers.cullEntries();
  const kept = placeLabels(reservedRects, { building: toCandidates(building), street: toCandidates(street) }, terrain);
  for (const e of building) e.el.style.visibility = kept.has(e.id) ? '' : 'hidden';
  for (const e of street) e.el.style.visibility = kept.has(e.id) ? '' : 'hidden';

  return keptTactical;
}

// ---------------------------------------------------------------- #28 layer toggle + opacity panel

// Each overlay the Live map can show/hide + fade independently. Order = display order in the panel.
export type LayerKey = 'basemap' | 'grid' | 'zones' | 'structures' | 'streets' | 'routes' | 'objectives' | 'beacons';
export interface LayerSetting { show: boolean; opacity: number; }   // opacity 0..1
export type LayerSettings = Record<LayerKey, LayerSetting>;
export const LAYER_DEFS: { key: LayerKey; name: string }[] = [
  { key: 'basemap', name: 'Satellite basemap' },
  { key: 'grid', name: 'Grid' },
  { key: 'zones', name: 'Zones' },
  { key: 'structures', name: 'Structures' },
  { key: 'streets', name: 'Streets' },
  { key: 'routes', name: 'Routes' },
  { key: 'objectives', name: 'Objectives / POIs' },
  { key: 'beacons', name: 'Beacons' },
];

const LAYER_LS_KEY = 'fc_layers';
export const defaultLayerSettings = (): LayerSettings =>
  Object.fromEntries(LAYER_DEFS.map((d) => [d.key, { show: true, opacity: 1 }])) as LayerSettings;
export function loadLayerSettings(): LayerSettings {
  const s = defaultLayerSettings();
  try {
    const raw = localStorage.getItem(LAYER_LS_KEY);
    if (raw) {
      const p = JSON.parse(raw) as Partial<Record<LayerKey, Partial<LayerSetting>>>;
      for (const k of Object.keys(s) as LayerKey[]) {
        const v = p[k];
        if (v) s[k] = { show: v.show !== false, opacity: typeof v.opacity === 'number' ? Math.min(1, Math.max(0, v.opacity)) : 1 };
      }
    }
  } catch { /* ignore malformed persisted state */ }
  return s;
}
export function saveLayerSettings(s: LayerSettings): void {
  try { localStorage.setItem(LAYER_LS_KEY, JSON.stringify(s)); } catch { /* ignore quota / private mode */ }
}

// GL (vector) layers keyed by layer group. `dataDriven` = the paint prop is a per-feature expression
// (zones' fill-opacity) so we SCALE it (× factor) rather than replace it, preserving per-feature opacity.
type GlTarget = { id: string; prop: string; base?: number; dataDriven?: boolean };
const GL_TARGETS: Partial<Record<LayerKey, GlTarget[]>> = {
  grid: [{ id: 'ao-grid-line', prop: 'line-opacity', base: 0.35 }],
  zones: [{ id: 'zones-fill', prop: 'fill-opacity', dataDriven: true }, { id: 'zones-outline', prop: 'line-opacity', base: 0.9 }],
  structures: [{ id: 'structures-outline', prop: 'line-opacity', base: 0.5 }],
  streets: [{ id: 'streets-line', prop: 'line-opacity', base: 0.9 }],
  routes: [{ id: 'routes-line', prop: 'line-opacity', base: 0.9 }],
};
// DOM-marker layers keyed by group → CSS selector(s) of the marker elements.
const DOM_TARGETS: Partial<Record<LayerKey, string>> = {
  grid: '.grid-label', zones: '.zone-label', structures: '.structure-badge',
  streets: '.street-label', routes: '.route-arrow,.route-label',
  objectives: '.poi-marker', beacons: '.pos-marker',
};

/**
 * Apply a {@link LayerSettings} to the map: MapLibre visibility + paint-opacity for GL layers (basemap
 * raster, grid, zones, structures, streets, routes) and display/opacity for the DOM markers (grid/zone/
 * street labels, structure badges, route arrows+labels, objective/POI + beacon markers). Idempotent — call
 * it after any layer rebuild or marker re-creation, and whenever the settings change.
 */
export function applyLayerPanel(m: maplibregl.Map, container: HTMLElement | null, s: LayerSettings): void {
  if (!m.isStyleLoaded()) return;
  // Basemap raster layer(s) — the id varies by chosen base, so target every raster layer in the style.
  const bm = s.basemap;
  for (const layer of m.getStyle()?.layers ?? []) {
    if (layer.type !== 'raster') continue;
    try {
      m.setLayoutProperty(layer.id, 'visibility', bm.show ? 'visible' : 'none');
      m.setPaintProperty(layer.id, 'raster-opacity', bm.opacity);
    } catch { /* layer not ready */ }
  }
  // GL vector overlays.
  for (const [key, targets] of Object.entries(GL_TARGETS) as [LayerKey, GlTarget[]][]) {
    const set = s[key]; if (!set) continue;
    for (const t of targets) {
      if (!m.getLayer(t.id)) continue;
      try {
        m.setLayoutProperty(t.id, 'visibility', set.show ? 'visible' : 'none');
        const val = t.dataDriven ? ['*', ['get', 'opacity'], set.opacity] : (t.base ?? 1) * set.opacity;
        m.setPaintProperty(t.id, t.prop, val);
      } catch { /* layer not ready */ }
    }
  }
  // DOM markers.
  if (container) for (const [key, sel] of Object.entries(DOM_TARGETS) as [LayerKey, string][]) {
    const set = s[key]; if (!set) continue;
    container.querySelectorAll<HTMLElement>(sel).forEach((elm) => {
      elm.style.display = set.show ? '' : 'none';
      elm.style.opacity = String(set.opacity);
    });
  }
}
