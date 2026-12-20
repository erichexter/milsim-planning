/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/pages/Editor.tsx
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
import { useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router';
import type { RequestTransformFunction } from 'maplibre-gl'; // PLANNING CHANGE: type only (#1029)
import maplibregl from './maplibre'; // PLANNING CHANGE: the CSP build, see maplibre.ts
import 'maplibre-gl/dist/maplibre-gl.css';
import { BASES, EVENT_MAP, isBasemapLayer, withEventMap } from './basemaps';
import { ringCenter } from '@erichexter/map-editor/map/eventBasemapForm'; // PLANNING CHANGE: from the package, same file
import BaseLayerPanel from './BaseLayerPanel';
// PLANNING CHANGE: type-only imports (Planning compiles with verbatimModuleSyntax).
import { api, ApiError, type PlanningAudience, type PlanningPoi, type UnitChoice, type EventBasemap, type GeoPolygon, type GridConfig, type GridLabelPlacement, type GridLabelSize, type GridMode, type Route, type Zone, type ZoneType, type Structure, type Street } from './api';
import {
  setBoundaryLayers, setGridLayers, computeGrid, GridLabelMarkers, boundarySW,
  setRouteLayers, RouteMarkers, setZoneLayers, ZoneMarkers,
  setStructureLayers, StructureMarkers, setStreetLayers, StreetMarkers,
} from './ao';
import { readMapDraft, writeMapDraft, clearMapDraft, type MapDraft } from '@/lib/mapDraft'; // PLANNING CHANGE: drafts on the device (#1083)
import { OBJECTIVE_STATES, objectiveStateName, AFFILIATIONS, affiliationRingHex, type AffiliationName } from '@erichexter/map-editor/objectiveState'; // PLANNING CHANGE: type-only, and from the package

// Webmap editor (E3 / WEB-5): faction leader builds the gameplan. Base = free rasters (no key). POIs
// from a symbology set (leader picks the color). WEB-5 adds two leader-authored, event-scoped layers,
// persisted over REST: the AO play-area boundary (in/out-of-play) and a configurable grid overlay.

// Basemaps: one shared definition (Field Kit builds swap in the box's own tiles) — see map/basemaps.ts.

// Placeholder for the MIL-STD-2525 / APP-6 set (real SVGs swap in). glyph = quick field read.
const ICONS = [
  { type: 'ATTACK', glyph: '⚔' }, { type: 'DEFEND', glyph: '⛨' }, { type: 'RALLY', glyph: '★' },
  { type: 'HAZARD', glyph: '☢' }, { type: 'RECON', glyph: '◉' }, { type: 'OBJECTIVE', glyph: '⬢' }, { type: 'CUSTOM', glyph: '✚' },
  // Additive tactical symbols (mirror Gameplan.tsx / backend IconType). FOB is the headline.
  { type: 'FOB', glyph: '⌂' }, { type: 'COVER', glyph: '⛰' }, { type: 'CACHE', glyph: '▣' },
  { type: 'VEHICLE', glyph: '⛟' }, { type: 'CONTACT', glyph: '◆' }, { type: 'MEDIC', glyph: '⛑' },
];

interface Poi { id: number; type: string; glyph: string; color: number; lng: number; lat: number; objective: boolean; name?: string; affiliation: AffiliationName;
  /* PLANNING CHANGE: who sees it, and whether a send takes it. */ audience?: string; unitId?: string | null; leadersOnly?: boolean; }

/* PLANNING CHANGE (#1028): Planning saves points, with who sees them. Tracking's editor keeps points as
 * a draft because Tracking's Gameplan owns live objectives; Planning has no Gameplan before the send, so
 * the side's planned points live here and go to Tracking with the side. The audience is kept on the map
 * container's dataset as "Faction", "Leaders", "Platoon:<id>" or "Squad:<id>", like the other tool state. */
const parseAudience = (v: string | undefined): PlanningAudience => {
  const [scope, unitId] = (v || 'Faction').split(':');
  return { scope: scope as PlanningAudience['scope'], unitId: unitId || null };
};
const fromSaved = (s: PlanningPoi): Poi => {
  const type = s.icon.toUpperCase();
  return {
    id: s.wireId, type, glyph: ICONS.find((i) => i.type === type)?.glyph ?? '✚', color: s.color,
    lng: s.lonE7 / 1e7, lat: s.latE7 / 1e7, objective: s.objective, name: s.name ?? undefined,
    affiliation: (s.affiliation as AffiliationName) || 'Unknown',
    audience: s.audience.scope, unitId: s.audience.unitId ?? null, leadersOnly: s.leadersOnly,
  };
};
const audienceLabel = (p: Poi, units: UnitChoice[]) =>
  p.leadersOnly ? 'leaders · not sent'
    : p.audience === 'Platoon' || p.audience === 'Squad' ? (units.find((u) => u.id === p.unitId)?.name ?? p.audience.toLowerCase())
    : 'everyone';
const hex = (n: number) => '#' + (n & 0xffffff).toString(16).padStart(6, '0');

// Out-of-play / tactical zone types + their per-type default fill color (mirrors ZoneEndpoints.DefaultColor).
const ZONE_TYPES: { type: ZoneType; label: string; hex: string }[] = [
  { type: 'OutOfPlay', label: 'Out of play', hex: '#ef4444' },
  { type: 'Staging', label: 'Staging', hex: '#3b82f6' },
  { type: 'Spawn', label: 'Spawn', hex: '#22c55e' },
  { type: 'NoFire', label: 'No fire', hex: '#f59e0b' },
  { type: 'Objective', label: 'Objective', hex: '#a855f7' },
  { type: 'Custom', label: 'Custom', hex: '#9ca3af' },
];
const zoneDefaultHex = (t: ZoneType) => ZONE_TYPES.find((z) => z.type === t)?.hex ?? '#9ca3af';

// In-progress boundary draft (vertices + connecting line) — dashed, distinct from the saved boundary.
function setDraftLayers(m: maplibregl.Map, verts: [number, number][]) {
  for (const id of ['ao-draft-line', 'ao-draft-pts']) if (m.getLayer(id)) m.removeLayer(id);
  if (m.getSource('ao-draft')) m.removeSource('ao-draft');
  if (!verts.length) return;
  const feats: GeoJSON.Feature[] = [];
  if (verts.length >= 2) feats.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: verts } });
  verts.forEach((v) => feats.push({ type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: v } }));
  m.addSource('ao-draft', { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'ao-draft-line', type: 'line', source: 'ao-draft', filter: ['==', '$type', 'LineString'], paint: { 'line-color': '#ffd23d', 'line-dasharray': [2, 1], 'line-width': 2 } });
  m.addLayer({ id: 'ao-draft-pts', type: 'circle', source: 'ao-draft', filter: ['==', '$type', 'Point'], paint: { 'circle-radius': 4, 'circle-color': '#ffd23d', 'circle-stroke-color': '#000', 'circle-stroke-width': 1 } });
}

// In-progress route draft (ordered waypoints + connecting line) — dashed, in the chosen route color.
function setRouteDraftLayers(m: maplibregl.Map, verts: [number, number][], color: string) {
  for (const id of ['route-draft-line', 'route-draft-pts']) if (m.getLayer(id)) m.removeLayer(id);
  if (m.getSource('route-draft')) m.removeSource('route-draft');
  if (!verts.length) return;
  const feats: GeoJSON.Feature[] = [];
  if (verts.length >= 2) feats.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: verts } });
  verts.forEach((v) => feats.push({ type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: v } }));
  m.addSource('route-draft', { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'route-draft-line', type: 'line', source: 'route-draft', filter: ['==', '$type', 'LineString'], paint: { 'line-color': color, 'line-dasharray': [2, 1], 'line-width': 3 } });
  m.addLayer({ id: 'route-draft-pts', type: 'circle', source: 'route-draft', filter: ['==', '$type', 'Point'], paint: { 'circle-radius': 4, 'circle-color': color, 'circle-stroke-color': '#000', 'circle-stroke-width': 1 } });
}

// In-progress zone draft (polygon vertices + connecting line, closed back to the start) — dashed, in the
// chosen zone color. Mirrors setDraftLayers/setRouteDraftLayers.
function setZoneDraftLayers(m: maplibregl.Map, verts: [number, number][], color: string) {
  for (const id of ['zone-draft-line', 'zone-draft-pts']) if (m.getLayer(id)) m.removeLayer(id);
  if (m.getSource('zone-draft')) m.removeSource('zone-draft');
  if (!verts.length) return;
  const feats: GeoJSON.Feature[] = [];
  // Draw the ring closed once there are 3+ vertices so the shaded area reads while drawing.
  const line = verts.length >= 3 ? [...verts, verts[0]] : verts;
  if (line.length >= 2) feats.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: line } });
  verts.forEach((v) => feats.push({ type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: v } }));
  m.addSource('zone-draft', { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'zone-draft-line', type: 'line', source: 'zone-draft', filter: ['==', '$type', 'LineString'], paint: { 'line-color': color, 'line-dasharray': [2, 1], 'line-width': 2 } });
  m.addLayer({ id: 'zone-draft-pts', type: 'circle', source: 'zone-draft', filter: ['==', '$type', 'Point'], paint: { 'circle-radius': 4, 'circle-color': color, 'circle-stroke-color': '#000', 'circle-stroke-width': 1 } });
}

// In-progress street draft (ordered waypoints + connecting line) — its own source so it never clashes with
// the route draft. Dashed, in the street tint. Mirrors setRouteDraftLayers.
function setStreetDraftLayers(m: maplibregl.Map, verts: [number, number][], color: string) {
  for (const id of ['street-draft-line', 'street-draft-pts']) if (m.getLayer(id)) m.removeLayer(id);
  if (m.getSource('street-draft')) m.removeSource('street-draft');
  if (!verts.length) return;
  const feats: GeoJSON.Feature[] = [];
  if (verts.length >= 2) feats.push({ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: verts } });
  verts.forEach((v) => feats.push({ type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: v } }));
  m.addSource('street-draft', { type: 'geojson', data: { type: 'FeatureCollection', features: feats } });
  m.addLayer({ id: 'street-draft-line', type: 'line', source: 'street-draft', filter: ['==', '$type', 'LineString'], paint: { 'line-color': color, 'line-dasharray': [2, 1], 'line-width': 3 } });
  m.addLayer({ id: 'street-draft-pts', type: 'circle', source: 'street-draft', filter: ['==', '$type', 'Point'], paint: { 'circle-radius': 4, 'circle-color': color, 'circle-stroke-color': '#000', 'circle-stroke-width': 1 } });
}
const STREET_TINT = '#e5b769';

// ---- Print-quality map export ----------------------------------------------------------------
// A high-res PNG of the map for printing physical event maps: the GL basemap + vector layers drawn into
// a 2D canvas at `scale`×, then every visible DOM marker (building numbers, street/grid/zone/route labels)
// re-drawn on top so the result is crisp at print size rather than an upscaled screenshot. No external
// library. Requires the map to be created with `preserveDrawingBuffer: true`.
function roundRect(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, radius: number) {
  const rr = Math.max(0, Math.min(radius, w / 2, h / 2));
  ctx.beginPath();
  ctx.moveTo(x + rr, y);
  ctx.arcTo(x + w, y, x + w, y + h, rr);
  ctx.arcTo(x + w, y + h, x, y + h, rr);
  ctx.arcTo(x, y + h, x, y, rr);
  ctx.arcTo(x, y, x + w, y, rr);
  ctx.closePath();
}

// Which layers the export can include. Toggling one flips its GL layer(s) + DOM marker(s) on the LIVE map,
// so the on-screen editor AND the exported image (PNG, and the PNG inside the KMZ) reflect the same choice.
// `basemap` targets every basemap layer: the raster, or the vector streets style's layers (isBasemapLayer).
const EXPORT_LAYERS: { key: string; name: string; gl: string[]; dom: string[] }[] = [
  { key: 'basemap', name: 'Basemap', gl: [], dom: [] },
  { key: 'boundary', name: 'AO boundary', gl: ['ao-outside-fill', 'ao-boundary-line'], dom: [] },
  { key: 'grid', name: 'Grid', gl: ['ao-grid-line'], dom: ['.grid-label'] },
  { key: 'structures', name: 'Structures + numbers', gl: ['structures-outline'], dom: ['.structure-badge'] },
  { key: 'streets', name: 'Streets', gl: ['streets-line'], dom: ['.street-label'] },
  { key: 'zones', name: 'Zones', gl: ['zones-fill', 'zones-outline'], dom: ['.zone-label'] },
  { key: 'routes', name: 'Routes', gl: ['routes-line'], dom: ['.route-arrow', '.route-label'] },
];
export type ExportLayerState = Record<string, boolean>;

function applyExportLayers(map: maplibregl.Map, container: HTMLElement, on: ExportLayerState) {
  if (!map.isStyleLoaded()) return;
  const bmOn = on.basemap !== false;
  for (const layer of map.getStyle()?.layers ?? []) {
    if (isBasemapLayer(layer as { type: string; source?: unknown })) { try { map.setLayoutProperty(layer.id, 'visibility', bmOn ? 'visible' : 'none'); } catch { /* not ready */ } }
  }
  for (const grp of EXPORT_LAYERS) {
    if (grp.key === 'basemap') continue;
    const vis = on[grp.key] !== false;
    for (const id of grp.gl) { try { if (map.getLayer(id)) map.setLayoutProperty(id, 'visibility', vis ? 'visible' : 'none'); } catch { /* not ready */ } }
    for (const sel of grp.dom) container.querySelectorAll<HTMLElement>(sel).forEach((el) => { el.style.display = vis ? '' : 'none'; });
  }
}

// Grid line + label color. White reads over dark terrain; black reads better over light/sandy imagery
// (and on a printed map). Re-applied after every grid rebuild (setGridLayers resets the paint to white).
function applyGridColor(map: maplibregl.Map, container: HTMLElement, color: 'white' | 'black') {
  const c = color === 'black' ? '#000000' : '#ffffff';
  try { if (map.getLayer('ao-grid-line')) map.setPaintProperty('ao-grid-line', 'line-color', c); } catch { /* not ready */ }
  // Flip the grid labels to match; their text-shadow (opposite color) keeps them legible either way.
  container.querySelectorAll<HTMLElement>('.grid-label').forEach((el) => {
    el.style.color = c;
    el.style.textShadow = color === 'black' ? '0 0 2px #fff, 0 0 2px #fff' : '0 0 2px #000, 0 0 2px #000';
  });
}

// Draw the GL basemap+layers, then composite every visible DOM marker on top, into a scale× 2D canvas.
function captureMapCanvas(map: maplibregl.Map, container: HTMLElement, scale: number): HTMLCanvasElement {
  const gl = map.getCanvas();
  const out = document.createElement('canvas');
  out.width = Math.round(gl.clientWidth * scale);
  out.height = Math.round(gl.clientHeight * scale);
  const ctx = out.getContext('2d')!;
  ctx.drawImage(gl, 0, 0, out.width, out.height);
  const cr = container.getBoundingClientRect();
  container.querySelectorAll<HTMLElement>('.maplibregl-marker').forEach((el) => {
    if (el.style.visibility === 'hidden' || el.style.display === 'none' || el.offsetParent === null) return;
    const r = el.getBoundingClientRect();
    const text = (el.textContent ?? '').trim();
    if (r.width === 0 || r.height === 0 || !text) return;
    const x = (r.left - cr.left) * scale, y = (r.top - cr.top) * scale;
    const bw = r.width * scale, bh = r.height * scale;
    const cs = getComputedStyle(el);
    const bg = cs.backgroundColor || '';
    const solid = bg !== '' && bg !== 'transparent' && !bg.startsWith('rgba(0, 0, 0, 0');
    const fontPx = Math.max(9, parseFloat(cs.fontSize) || 11) * scale;
    ctx.font = `${cs.fontWeight || '600'} ${fontPx}px ${cs.fontFamily || 'sans-serif'}`;
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    const cx = x + bw / 2, cy = y + bh / 2;
    if (solid) {
      roundRect(ctx, x, y, bw, bh, 4 * scale);
      ctx.fillStyle = bg; ctx.fill();
      if ((parseFloat(cs.borderWidth) || 0) > 0) {
        ctx.lineWidth = Math.max(1, parseFloat(cs.borderWidth) * scale);
        ctx.strokeStyle = cs.borderColor || '#0000'; ctx.stroke();
      }
      ctx.fillStyle = cs.color || '#fff'; ctx.fillText(text, cx, cy);
    } else {
      // Transparent label (street/grid/zone name): dark outline so it reads over satellite imagery.
      ctx.lineWidth = Math.max(2, 2 * scale); ctx.strokeStyle = 'rgba(0,0,0,0.85)';
      ctx.strokeText(text, cx, cy);
      ctx.fillStyle = cs.color || '#fff'; ctx.fillText(text, cx, cy);
    }
  });
  return out;
}

function downloadBlob(blob: Blob | null, filename: string) {
  if (!blob) return;
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = filename;
  document.body.appendChild(a); a.click(); a.remove();
  URL.revokeObjectURL(url);
}

function exportMapPng(map: maplibregl.Map, container: HTMLElement, scale = 3, filename = 'ao-map.png') {
  const run = () => captureMapCanvas(map, container, scale).toBlob((b) => downloadBlob(b, filename), 'image/png');
  if (map.areTilesLoaded()) run(); else map.once('idle', run);
}

// ---- Minimal stored (uncompressed) ZIP so we can emit a KMZ with no dependency ----------------
const CRC_TABLE = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = (c & 1) ? (0xEDB88320 ^ (c >>> 1)) : (c >>> 1); t[n] = c >>> 0; }
  return t;
})();
function crc32(buf: Uint8Array): number {
  let c = 0xFFFFFFFF;
  for (let i = 0; i < buf.length; i++) c = CRC_TABLE[(c ^ buf[i]) & 0xFF] ^ (c >>> 8);
  return (c ^ 0xFFFFFFFF) >>> 0;
}
function makeStoredZip(files: { name: string; data: Uint8Array }[], mime: string): Blob {
  const enc = new TextEncoder();
  const parts: Uint8Array[] = [];
  const central: Uint8Array[] = [];
  let offset = 0;
  for (const f of files) {
    const nameBytes = enc.encode(f.name);
    const crc = crc32(f.data);
    const size = f.data.length;
    const lh = new DataView(new ArrayBuffer(30));
    lh.setUint32(0, 0x04034b50, true); lh.setUint16(4, 20, true);
    lh.setUint32(14, crc, true); lh.setUint32(18, size, true); lh.setUint32(22, size, true);
    lh.setUint16(26, nameBytes.length, true);
    parts.push(new Uint8Array(lh.buffer), nameBytes, f.data);
    const ch = new DataView(new ArrayBuffer(46));
    ch.setUint32(0, 0x02014b50, true); ch.setUint16(4, 20, true); ch.setUint16(6, 20, true);
    ch.setUint32(16, crc, true); ch.setUint32(20, size, true); ch.setUint32(24, size, true);
    ch.setUint16(28, nameBytes.length, true); ch.setUint32(42, offset, true);
    central.push(new Uint8Array(ch.buffer), nameBytes);
    offset += 30 + nameBytes.length + size;
  }
  const centralSize = central.reduce((s, c) => s + c.length, 0);
  const eocd = new DataView(new ArrayBuffer(22));
  eocd.setUint32(0, 0x06054b50, true);
  eocd.setUint16(8, files.length, true); eocd.setUint16(10, files.length, true);
  eocd.setUint32(12, centralSize, true); eocd.setUint32(16, offset, true);
  return new Blob([...parts, ...central, new Uint8Array(eocd.buffer)] as BlobPart[], { type: mime });
}
function escapeXml(s: string) { return s.replace(/[<>&'"]/g, (c) => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', "'": '&apos;', '"': '&quot;' }[c] as string)); }

// KMZ = the map PNG as a geo-located GroundOverlay (LatLonBox = current viewport bounds), loadable in
// Google Earth / most GIS. At milsim-field scale the Mercator↔equirectangular difference is negligible.
function exportMapKmz(map: maplibregl.Map, container: HTMLElement, scale = 3, filename = 'ao-map.kmz', name = 'AO Map') {
  const run = () => captureMapCanvas(map, container, scale).toBlob(async (blob) => {
    if (!blob) return;
    const png = new Uint8Array(await blob.arrayBuffer());
    const b = map.getBounds();
    const kml =
      `<?xml version="1.0" encoding="UTF-8"?>\n<kml xmlns="http://www.opengis.net/kml/2.2">\n <GroundOverlay>\n` +
      `  <name>${escapeXml(name)}</name>\n  <Icon><href>overlay.png</href></Icon>\n` +
      `  <LatLonBox><north>${b.getNorth()}</north><south>${b.getSouth()}</south>` +
      `<east>${b.getEast()}</east><west>${b.getWest()}</west><rotation>0</rotation></LatLonBox>\n` +
      ` </GroundOverlay>\n</kml>\n`;
    const kmz = makeStoredZip(
      [{ name: 'doc.kml', data: new TextEncoder().encode(kml) }, { name: 'overlay.png', data: png }],
      'application/vnd.google-earth.kmz');
    downloadBlob(kmz, filename);
  }, 'image/png');
  if (map.areTilesLoaded()) run(); else map.once('idle', run);
}

/* PLANNING CHANGE (#1029): hooks for the PDF trace layer, which is Planning's and not Tracking's.
 * `planningPanel` is drawn in the tools column under the base layer; `onMap` gets the map once it
 * exists; `transformRequest` lets Planning's own tile requests carry the session. */
export interface EditorProps {
  planningPanel?: React.ReactNode;
  onMap?: (m: maplibregl.Map) => void;
  transformRequest?: RequestTransformFunction;
}

export default function Editor({ planningPanel, onMap, transformRequest }: EditorProps = {}) { // PLANNING CHANGE: props
  const { planId: id } = useParams(); // PLANNING CHANGE: Planning's route names the plan
  const el = useRef<HTMLDivElement>(null);
  const map = useRef<maplibregl.Map | undefined>(undefined); // PLANNING CHANGE: React 19's useRef needs an initial value
  const markers = useRef<Record<number, maplibregl.Marker>>({});
  const gridMarkers = useRef(new GridLabelMarkers());
  const routeMarkers = useRef(new RouteMarkers());
  const zoneMarkers = useRef(new ZoneMarkers());
  const structureMarkers = useRef(new StructureMarkers());
  const streetMarkers = useRef(new StreetMarkers());
  const [base, setBase] = useState('Satellite');
  const [icon, setIcon] = useState(ICONS[0]);
  const [color, setColor] = useState('#3d7dff');
  const [objName, setObjName] = useState('');          // optional objective name applied on placement
  const [affiliation, setAffiliation] = useState<AffiliationName>('Unknown');  // APP-6-lite affiliation on placement
  const [pois, setPois] = useState<Poi[]>([]);
  const [audience, setAudience] = useState('Faction');        // PLANNING CHANGE: who sees the next point or zone
  const [units, setUnits] = useState<UnitChoice[]>([]);        // PLANNING CHANGE: the side's platoons and squads
  const next = useRef(1);

  // --- WEB-5 state: AO boundary + grid ---
  // PLANNING CHANGE (#1083, M2 review M2): a shape left half drawn (Done, the side menu, a reload, a failed
  // save) comes back from the device. Read once, before the draw state below takes its first values.
  const [restored] = useState<MapDraft | null>(() => readMapDraft(id));
  const was = (k: MapDraft['kind']) => restored?.kind === k;
  const [boundary, setBoundary] = useState<GeoPolygon | null>(null);
  const [grid, setGrid] = useState<GridConfig>({ mode: 'None', cellMeters: 100, originLatE7: null, originLonE7: null });
  const [drawing, setDrawing] = useState(was('boundary')); // PLANNING CHANGE: restored draft
  const [verts, setVerts] = useState<[number, number][]>(was('boundary') ? restored!.verts : []);
  const [status, setStatus] = useState(restored ? `Your unfinished ${restored.kind} is back. Finish it or cancel it.` : ''); // PLANNING CHANGE
  // Owner-supplied event basemap ("Event map"): the saved one, plus the form that edits it.
  const [eventBase, setEventBase] = useState<EventBasemap | null>(null);
  const bases = withEventMap(eventBase);
  const baseKey = base === EVENT_MAP ? `${base}|${JSON.stringify(eventBase)}` : base;
  const drawRef = useRef(false);            // live draw flag for the stable click handler
  useEffect(() => { drawRef.current = drawing; }, [drawing]);

  // --- movement routes (axis of advance): stored per-event, REST-fetched like the boundary ---
  const [routes, setRoutes] = useState<Route[]>([]);
  const [routeDrawing, setRouteDrawing] = useState(was('route')); // PLANNING CHANGE: restored draft
  const [routeVerts, setRouteVerts] = useState<[number, number][]>(was('route') ? restored!.verts : []);
  const [routeLabel, setRouteLabel] = useState((was('route') && restored!.label) || 'Axis Red');
  const [routeColor, setRouteColor] = useState((was('route') && restored!.color) || '#ff4d4d');
  const routeDrawRef = useRef(false);
  useEffect(() => { routeDrawRef.current = routeDrawing; }, [routeDrawing]);

  // --- out-of-play / tactical zones: typed polygons, stored per-event, REST-fetched like the boundary ---
  const [zones, setZones] = useState<Zone[]>([]);
  const [zoneDrawing, setZoneDrawing] = useState(was('zone')); // PLANNING CHANGE: restored draft
  const [zoneVerts, setZoneVerts] = useState<[number, number][]>(was('zone') ? restored!.verts : []);
  const restoredZoneType = was('zone') && ZONE_TYPES.some((z) => z.type === restored!.zoneType) ? (restored!.zoneType as ZoneType) : 'OutOfPlay';
  const [zoneType, setZoneType] = useState<ZoneType>(restoredZoneType);
  const [zoneColor, setZoneColor] = useState((was('zone') && restored!.color) || zoneDefaultHex(restoredZoneType));
  const [zoneOpacity, setZoneOpacity] = useState(was('zone') && restored!.opacity != null ? restored!.opacity : 25);   // percent, 0–100
  const [zoneLabel, setZoneLabel] = useState((was('zone') && restored!.label) || '');
  const zoneDrawRef = useRef(false);
  useEffect(() => { zoneDrawRef.current = zoneDrawing; }, [zoneDrawing]);

  // --- #27 structures (numbered buildings) + streets (named roads): persisted per-event over REST ---
  const [structures, setStructures] = useState<Structure[]>([]);
  const [streets, setStreets] = useState<Street[]>([]);
  const [structurePlacing, setStructurePlacing] = useState(false);   // click-to-place structure mode
  const [structureLabel, setStructureLabel] = useState('');          // optional label applied on placement
  const structurePlaceRef = useRef(false);
  const structureLabelRef = useRef('');
  useEffect(() => { structurePlaceRef.current = structurePlacing; }, [structurePlacing]);
  useEffect(() => { structureLabelRef.current = structureLabel; }, [structureLabel]);
  const [streetDrawing, setStreetDrawing] = useState(was('street')); // PLANNING CHANGE: restored draft
  const [streetVerts, setStreetVerts] = useState<[number, number][]>(was('street') ? restored!.verts : []);
  const [streetName, setStreetName] = useState((was('street') && restored!.label) || 'Main St');
  const streetDrawRef = useRef(false);
  useEffect(() => { streetDrawRef.current = streetDrawing; }, [streetDrawing]);

  // PLANNING CHANGE (#1083, M2 review M2): write the open draw to the device on every vertex. When no draw
  // is open, leave the stored draft alone: a finished shape is cleared from the device only once its save
  // succeeds, so a reload while the save is in flight, or a save that fails, still has it.
  useEffect(() => {
    const d: MapDraft | null =
      drawing ? { kind: 'boundary', verts }
      : routeDrawing ? { kind: 'route', verts: routeVerts, label: routeLabel, color: routeColor }
      : zoneDrawing ? { kind: 'zone', verts: zoneVerts, zoneType, color: zoneColor, opacity: zoneOpacity, label: zoneLabel }
      : streetDrawing ? { kind: 'street', verts: streetVerts, label: streetName }
      : null;
    if (!d) return;
    if (d.verts.length) writeMapDraft(id, d); else clearMapDraft(id);
  }, [id, drawing, verts, routeDrawing, routeVerts, routeLabel, routeColor, zoneDrawing, zoneVerts, zoneType, zoneColor, zoneOpacity, zoneLabel, streetDrawing, streetVerts, streetName]);
  const [osmBusy, setOsmBusy] = useState(false);   // Import-from-OSM in flight (Overpass can be slow)
  // #40 building-numbering strategy the leader picks for the import.
  const [numbering, setNumbering] = useState<'sequential' | 'streetBlock'>('streetBlock');

  // Export: per-layer include toggles + grid line color. Applied to the LIVE map (re-applied at the end
  // of applyRef so they survive rebuilds), so the on-screen editor and the PNG/KMZ export always match.
  const [exportLayers, setExportLayers] = useState<ExportLayerState>(() => Object.fromEntries(EXPORT_LAYERS.map((l) => [l.key, true])));
  // Grid line/label color rides ON the persisted grid config (not local-only state) so it survives a
  // reload — the leader sets it once per event, like width/opacity. Derived from `grid`; the setter saves.
  const gridColor: 'white' | 'black' = grid.lineColor === 'black' ? 'black' : 'white';
  const setGridColor = (lineColor: 'white' | 'black') => saveGrid({ ...grid, lineColor });

  // Collapsible tool panels (persisted per-panel). A long sidebar of maps/streets/structures is hard to
  // work with, so each panel folds away and remembers its state across reloads.
  const [collapsed, setCollapsed] = useState<Record<string, boolean>>(() => {
    try { return JSON.parse(localStorage.getItem('editorPanelsCollapsed') || '{}'); } catch { return {}; }
  });
  const togglePanel = (pid: string) => setCollapsed((prev) => {
    const nextState = { ...prev, [pid]: !prev[pid] };
    try { localStorage.setItem('editorPanelsCollapsed', JSON.stringify(nextState)); } catch { /* ignore */ }
    return nextState;
  });
  const panelCls = (pid: string) => (collapsed[pid] ? 'panel collapsed' : 'panel');
  // A collapsible panel header: caret + title, click to fold. CSS (.panel.collapsed) hides the body.
  const panelHead = (pid: string, title: React.ReactNode, badge?: React.ReactNode) => (
    <h3 className="panel-head" onClick={() => togglePanel(pid)} role="button" aria-expanded={!collapsed[pid]}>
      <span className="panel-caret">{collapsed[pid] ? '▸' : '▾'}</span>{title}{badge}
    </h3>
  );

  // Restore the saved sidebar width on mount (the CSS var drives the `.editor` grid column).
  useEffect(() => {
    const w = localStorage.getItem('editorToolsWidth');
    if (w) document.documentElement.style.setProperty('--editor-tools-w', w);
  }, []);
  const [resizing, setResizing] = useState(false);
  // Drag the sidebar wider/narrower. Clamp 200–560px; persist on release and resize the map so MapLibre
  // re-fits its canvas to the new column width.
  const startResize = (e: React.MouseEvent) => {
    e.preventDefault();
    const startX = e.clientX;
    const cur = getComputedStyle(document.documentElement).getPropertyValue('--editor-tools-w').trim();
    const startW = parseInt(cur, 10) || 400;
    setResizing(true);
    const onMove = (ev: MouseEvent) => {
      const w = Math.min(560, Math.max(200, startW + (ev.clientX - startX)));
      document.documentElement.style.setProperty('--editor-tools-w', w + 'px');
    };
    const onUp = () => {
      document.removeEventListener('mousemove', onMove);
      document.removeEventListener('mouseup', onUp);
      setResizing(false);
      const w = getComputedStyle(document.documentElement).getPropertyValue('--editor-tools-w').trim();
      if (w) { try { localStorage.setItem('editorToolsWidth', w); } catch { /* ignore */ } }
      try { map.current?.resize(); } catch { /* map not ready */ }
    };
    document.addEventListener('mousemove', onMove);
    document.addEventListener('mouseup', onUp);
  };

  // Re-apply overlays (boundary shade + grid + draft) after a style swap or a data change. Kept in a
  // ref so the map event handlers always call the latest closure over current state.
  const applyRef = useRef<() => void>(() => {});
  useEffect(() => {
    applyRef.current = () => {
      const m = map.current; if (!m || !m.isStyleLoaded()) return;
      setBoundaryLayers(m, boundary);
      const c: [number, number] = [m.getCenter().lng, m.getCenter().lat];
      const g = computeGrid(grid, c, boundary);
      setGridLayers(m, g?.lines ?? null, { widthPx: grid.lineWidthPx, opacityPct: grid.lineOpacityPct, colorHex: gridColor === 'black' ? '#000000' : '#ffffff' });
      gridMarkers.current.render(m, g?.labels ?? [], g?.labelSize, gridColor);
      setDraftLayers(m, drawing ? verts : []);
      setZoneLayers(m, zones);
      zoneMarkers.current.render(m, zones);
      // #27: structures + streets (beneath routes/POIs).
      setStructureLayers(m, structures);
      structureMarkers.current.render(m, structures);
      setStreetLayers(m, streets);
      streetMarkers.current.render(m, streets);
      setRouteLayers(m, routes);
      routeMarkers.current.render(m, routes);
      setRouteDraftLayers(m, routeDrawing ? routeVerts : [], routeColor);
      setZoneDraftLayers(m, zoneDrawing ? zoneVerts : [], zoneColor);
      setStreetDraftLayers(m, streetDrawing ? streetVerts : [], STREET_TINT);
      // Re-apply the export layer toggles + grid color last, since the rebuilds above reset them.
      if (el.current) { applyExportLayers(m, el.current, exportLayers); applyGridColor(m, el.current, gridColor); }
    };
  }, [boundary, grid, drawing, verts, routes, routeDrawing, routeVerts, routeColor, zones, zoneDrawing, zoneVerts, zoneColor, structures, streets, streetDrawing, streetVerts, exportLayers, gridColor]);
  useEffect(() => { applyRef.current(); }, [boundary, grid, drawing, verts, routes, routeDrawing, routeVerts, routeColor, zones, zoneDrawing, zoneVerts, zoneColor, structures, streets, streetDrawing, streetVerts, exportLayers, gridColor]);

  useEffect(() => {
    if (!el.current) return;
    // preserveDrawingBuffer keeps the GL backbuffer readable so "Export PNG" can snapshot the basemap +
    // GL layers (a tiny perf cost, acceptable for the admin editor).
    // PLANNING CHANGE: MapLibre 5 (4.x has a critical XSS advisory) moved preserveDrawingBuffer into canvasContextAttributes.
    const m = new maplibregl.Map({ container: el.current, style: BASES[base], center: [-98.5, 31.5], zoom: 5, canvasContextAttributes: { preserveDrawingBuffer: true }, transformRequest }); // PLANNING CHANGE: transformRequest
    m.addControl(new maplibregl.NavigationControl(), 'top-right');
    onMap?.(m); // PLANNING CHANGE: the trace layer draws on this map
    m.on('click', (e) => {
      // #27: click-to-place a structure (auto-numbered server-side; optional label from the tool field).
      if (structurePlaceRef.current) {
        if (!id) { setStatus('No event id — structure not persisted.'); return; }
        const label = structureLabelRef.current.trim();
        api.createStructure(id, { latE7: Math.round(e.lngLat.lat * 1e7), lonE7: Math.round(e.lngLat.lng * 1e7), label: label || null })
          .then(() => api.structures(id).then((r) => { setStructures(r.structures); setStatus('Structure added.'); }))
          .catch((err) => setStatus('Structure add failed: ' + (err instanceof Error ? err.message : err)));
        return;
      }
      if (streetDrawRef.current) { setStreetVerts((v) => [...v, [e.lngLat.lng, e.lngLat.lat]]); return; }
      if (zoneDrawRef.current) { setZoneVerts((v) => [...v, [e.lngLat.lng, e.lngLat.lat]]); return; }
      if (routeDrawRef.current) { setRouteVerts((v) => [...v, [e.lngLat.lng, e.lngLat.lat]]); return; }
      if (drawRef.current) { setVerts((v) => [...v, [e.lngLat.lng, e.lngLat.lat]]); return; }
      const t = el.current!.dataset;
      const p: Poi = { id: next.current++, type: t.type!, glyph: t.glyph!, color: parseInt(t.color!, 16), lng: e.lngLat.lng, lat: e.lngLat.lat, objective: t.type === 'OBJECTIVE', name: t.type === 'OBJECTIVE' && t.name?.trim() ? t.name.trim() : undefined, affiliation: (t.aff as AffiliationName) || 'Unknown' };
      // PLANNING CHANGE: save the point with its audience; Tracking's editor only adds it to the draft.
      if (!id) { setPois((prev) => [...prev, p]); return; }
      api.createPoi(id, {
        icon: p.type.charAt(0) + p.type.slice(1).toLowerCase(), color: p.color,
        latE7: Math.round(p.lat * 1e7), lonE7: Math.round(p.lng * 1e7), radiusM: 0,
        objective: p.objective, name: p.name ?? null, affiliation: p.affiliation, audience: parseAudience(t.audience),
      }).then((saved) => setPois((prev) => [...prev, fromSaved(saved)]))
        .catch((err) => setStatus('Point not saved: ' + (err instanceof Error ? err.message : err)));
    });
    m.on('load', () => { m.resize(); applyRef.current(); });
    map.current = m;
    // Mobile/SPA: container often unsized (0-height) at init -> MapLibre renders blank with no resize.
    // Observe the container and resize on any size change.
    const ro = new ResizeObserver(() => m.resize());
    ro.observe(el.current);
    return () => { ro.disconnect(); gridMarkers.current.clear(); routeMarkers.current.clear(); zoneMarkers.current.clear(); structureMarkers.current.clear(); streetMarkers.current.clear(); m.remove(); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Base swap replaces the whole style (wiping custom layers) — re-apply once the new style is in.
  useEffect(() => {
    const m = map.current; if (!m) return;
    m.setStyle(bases[base] ?? BASES.Satellite);
    // 'styledata' can fire before the new style has finished loading, and applyRef bails until it has —
    // which left the AO, grid and zones off the map after a basemap switch. Re-apply on the first 'idle'
    // too, when the style is certainly in. applyRef is idempotent.
    m.once('styledata', () => applyRef.current());
    m.once('idle', () => applyRef.current());
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [baseKey]);

  // Load the persisted AO config for this event, then fit to the boundary if there is one.
  useEffect(() => {
    if (!id) return;
    api.aoConfig(id).then((cfg) => {
      setBoundary(cfg.boundary);
      setGrid(cfg.grid);
      // An event with its own map opens on it: that is the imagery the leader brought for this field.
      if (cfg.basemap) {
        setEventBase(cfg.basemap);
        setBase(EVENT_MAP);
      }
      const sw = boundarySW(cfg.boundary);
      const bb = cfg.boundary?.coordinates?.[0];
      if (bb?.length && map.current) {
        const b = new maplibregl.LngLatBounds();
        bb.forEach(([lng, lat]) => b.extend([lng, lat]));
        map.current.fitBounds(b, { padding: 60, maxZoom: 16, duration: 0 });
      }
      void sw;
    }).catch(() => {/* new event / not yet configured */});
    api.routes(id).then((r) => setRoutes(r.routes)).catch(() => {/* none yet */});
    api.zones(id).then((z) => setZones(z.zones)).catch(() => {/* none yet */});
    api.structures(id).then((r) => setStructures(r.structures)).catch(() => {/* none yet */});
    api.streets(id).then((r) => setStreets(r.streets)).catch(() => {/* none yet */});
    // PLANNING CHANGE: the saved points, and the units a point or zone can be for.
    api.pois(id).then((r) => setPois(r.pois.map(fromSaved))).catch(() => {/* none yet */});
    api.units(id).then(setUnits).catch(() => {/* no units yet */});
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id]);

  // keep the live POI tool selection on the container dataset (stable click handler reads it)
  useEffect(() => {
    if (!el.current) return;
    el.current.dataset.type = icon.type; el.current.dataset.glyph = icon.glyph;
    el.current.dataset.color = (parseInt(color.slice(1), 16)).toString(16);
    el.current.dataset.name = objName;
    el.current.dataset.aff = affiliation;
    el.current.dataset.audience = audience; // PLANNING CHANGE
  }, [icon, color, objName, affiliation, audience]);

  // render markers for pois (recreate each time so a state recolor re-fills the objective marker)
  useEffect(() => {
    const m = map.current; if (!m) return;
    const seen = new Set<number>();
    for (const p of pois) {
      seen.add(p.id);
      const dot = document.createElement('div');
      dot.className = 'poi-marker' + (p.objective ? ' objective' : ''); dot.textContent = p.glyph;
      dot.style.setProperty('--aff-ring', affiliationRingHex(p.affiliation));
      if (p.objective) {
        // Whole-objective coloring: fill the marker with its state color + label the state name.
        const stateName = objectiveStateName(p.color);
        dot.style.background = hex(p.color); dot.style.borderColor = '#fff'; dot.style.color = '#fff';
        dot.title = `${p.name ? p.name + ' · ' : ''}${p.type} (objective · ${stateName})`;
        const lbl = document.createElement('div'); lbl.className = 'poi-state-label'; lbl.textContent = p.name ? `${p.name} · ${stateName}` : stateName;
        dot.appendChild(lbl);
      } else {
        dot.style.color = hex(p.color); dot.style.borderColor = hex(p.color);
      }
      markers.current[p.id]?.remove();
      markers.current[p.id] = new maplibregl.Marker({ element: dot }).setLngLat([p.lng, p.lat]).addTo(m);
    }
    for (const k of Object.keys(markers.current).map(Number)) if (!seen.has(k)) { markers.current[k].remove(); delete markers.current[k]; }
  }, [pois]);

  const removePoi = (pid: number) => {
    markers.current[pid]?.remove(); delete markers.current[pid]; setPois((p) => p.filter((x) => x.id !== pid));
    if (id) api.deletePoi(id, pid).catch((err) => setStatus('Point not removed: ' + (err instanceof Error ? err.message : err))); // PLANNING CHANGE
  };
  // Set an existing objective's state (recolor path). Non-objective POIs keep arbitrary colors.
  const setPoiState = (id: number, packed: number) => setPois((ps) => ps.map((x) => x.id === id ? { ...x, color: packed } : x));
  // Set an existing draft POI's affiliation (local — the draft is authored, not yet persisted).
  const setPoiAffiliation = (id: number, aff: AffiliationName) => setPois((ps) => ps.map((x) => x.id === id ? { ...x, affiliation: aff } : x));
  // Local objective rename (this editor's POIs are a draft — persisted objectives are named in Gameplan).
  const renameObjectiveLocal = (pid: number) => {
    const cur = pois.find((x) => x.id === pid);
    const name = window.prompt('Objective name (leave blank to clear)', cur?.name ?? '');
    if (name == null) return;
    const trimmed = name.trim();
    setPois((ps) => ps.map((x) => x.id === pid ? { ...x, name: trimmed || undefined } : x));
    if (id) api.updatePoi(id, pid, { name: trimmed || null }).catch((err) => setStatus('Name not saved: ' + (err instanceof Error ? err.message : err))); // PLANNING CHANGE
  };
  const exportJson = () => {
    const blob = new Blob([JSON.stringify(pois.map((p) => ({ type: p.type, name: p.name ?? null, color: p.color, affiliation: p.affiliation, objective: p.objective, lat_e7: Math.round(p.lat * 1e7), lon_e7: Math.round(p.lng * 1e7) })), null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'gameplan-pois.json'; a.click();
  };

  // --- WEB-5 boundary drawing ---
  const startDraw = () => { if (routeDrawing || zoneDrawing || streetDrawing || structurePlacing) return; setVerts([]); setDrawing(true); setStatus('Click the map to add boundary vertices.'); };
  const cancelDraw = () => { setDrawing(false); setVerts([]); setStatus(''); clearMapDraft(id); }; // PLANNING CHANGE: drop the draft
  const undoVert = () => setVerts((v) => v.slice(0, -1));
  const finishDraw = async () => {
    if (verts.length < 3) { setStatus('Need at least 3 vertices.'); return; }
    const ring = [...verts, verts[0]];   // close it
    const poly: GeoPolygon = { type: 'Polygon', coordinates: [ring] };
    const before = boundary, drawn = verts; // PLANNING CHANGE: to give the shape back if the save fails
    setBoundary(poly); setDrawing(false); setVerts([]);
    if (id) { try { await api.putBoundary(id, poly); clearMapDraft(id); setStatus('Boundary saved.'); } catch (e) { setBoundary(before); setVerts(drawn); setDrawing(true); setStatus('Save failed: ' + (e instanceof Error ? e.message : e) + '. Your boundary is still here: try Finish again.'); } }
    else setStatus('Boundary set (no event id — not persisted).');
  };
  const clearBoundary = async () => {
    setBoundary(null); setDrawing(false); setVerts([]);
    if (id) { try { await api.putBoundary(id, null); setStatus('Boundary cleared.'); } catch (e) { setStatus('Clear failed: ' + (e instanceof Error ? e.message : e)); } }
  };

  // --- owner-supplied event basemap: Test URL loads one tile at the AO center, else the map center ---
  const basemapProbePoint = (): { lngLat: [number, number]; label: string } | null => {
    const c = ringCenter(boundary?.coordinates?.[0] as [number, number][] | undefined);
    if (c) return { lngLat: c, label: 'AO center' };
    const m = map.current; if (!m) return null;
    const mc = m.getCenter();
    return { lngLat: [mc.lng, mc.lat], label: 'map center' };
  };

  // --- movement route drawing (mirrors the boundary draw UX: vertex clicks, undo, finish, cancel) ---
  const packColor = (s: string) => parseInt(s.replace(/^#/, ''), 16) & 0xffffff;
  const hexColor = (n: number) => '#' + (n & 0xffffff).toString(16).padStart(6, '0');
  const reloadRoutes = () => id && api.routes(id).then((r) => setRoutes(r.routes)).catch(() => {});
  const startRoute = () => {
    if (drawing || zoneDrawing || streetDrawing || structurePlacing) return;   // one draw mode at a time — boundary/zone draw owns the clicks otherwise
    setRouteVerts([]); setRouteDrawing(true); setStatus('Click the map to add route waypoints (in order).');
  };
  const cancelRoute = () => { setRouteDrawing(false); setRouteVerts([]); setStatus(''); clearMapDraft(id); }; // PLANNING CHANGE: drop the draft
  const undoRouteVert = () => setRouteVerts((v) => v.slice(0, -1));
  const finishRoute = async () => {
    if (routeVerts.length < 2) { setStatus('A route needs at least 2 waypoints.'); return; }
    if (!routeLabel.trim()) { setStatus('Give the route a label first.'); return; }
    const points = routeVerts.map(([lng, lat]) => ({ latE7: Math.round(lat * 1e7), lonE7: Math.round(lng * 1e7) }));
    setRouteDrawing(false); setRouteVerts([]);
    if (!id) { setStatus('Route drawn (no event id — not persisted).'); return; }
    const drawn = routeVerts; // PLANNING CHANGE: give the route back if the save fails
    try { await api.createRoute(id, { label: routeLabel.trim(), color: packColor(routeColor), points }); clearMapDraft(id); reloadRoutes(); setStatus('Route saved.'); }
    catch (e) { setRouteVerts(drawn); setRouteDrawing(true); setStatus('Route save failed: ' + (e instanceof Error ? e.message : e) + '. Your route is still here: try Finish again.'); }
  };
  const deleteRoute = async (wireId: number) => {
    if (!id) return;
    try { await api.deleteRoute(id, wireId); reloadRoutes(); setStatus('Route removed.'); }
    catch (e) { setStatus('Route delete failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const renameRoute = async (wireId: number, current: string) => {
    const label = window.prompt('Route label', current);
    if (label == null || !label.trim() || !id) return;
    try { await api.updateRoute(id, wireId, { label: label.trim() }); reloadRoutes(); }
    catch (e) { setStatus('Rename failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const recolorRoute = async (wireId: number, color: string) => {
    if (!id) return;
    try { await api.updateRoute(id, wireId, { color: packColor(color) }); reloadRoutes(); }
    catch (e) { setStatus('Recolor failed: ' + (e instanceof Error ? e.message : e)); }
  };

  // --- zone drawing (mirrors the boundary draw UX: vertex clicks, undo, finish→close, cancel) ---
  const reloadZones = () => id && api.zones(id).then((z) => setZones(z.zones)).catch(() => {});
  // Picking a type sets the color to that type's default (leader can still override before finishing).
  const pickZoneType = (t: ZoneType) => { setZoneType(t); setZoneColor(zoneDefaultHex(t)); };
  const startZone = () => {
    if (drawing || routeDrawing || streetDrawing || structurePlacing) return;   // one draw mode owns the clicks at a time
    setZoneVerts([]); setZoneDrawing(true); setStatus('Click the map to add zone vertices (3+). Then finish to close + save.');
  };
  const cancelZone = () => { setZoneDrawing(false); setZoneVerts([]); setStatus(''); clearMapDraft(id); }; // PLANNING CHANGE: drop the draft
  const undoZoneVert = () => setZoneVerts((v) => v.slice(0, -1));
  const finishZone = async () => {
    if (zoneVerts.length < 3) { setStatus('A zone needs at least 3 vertices.'); return; }
    const ring = [...zoneVerts, zoneVerts[0]];   // close it
    const polygon: GeoPolygon = { type: 'Polygon', coordinates: [ring] };
    const drawn = zoneVerts; // PLANNING CHANGE: give the zone back if the save fails
    setZoneDrawing(false); setZoneVerts([]);
    if (!id) { setStatus('Zone drawn (no event id — not persisted).'); return; }
    try {
      await api.createZone(id, {
        type: zoneType, polygon, fillColorRgb: packColor(zoneColor),
        fillOpacityPct: zoneOpacity, label: zoneLabel.trim() || null,
        audience: parseAudience(audience), // PLANNING CHANGE: who sees the zone
      });
      clearMapDraft(id); reloadZones(); setStatus('Zone saved.');
    } catch (e) { setZoneVerts(drawn); setZoneDrawing(true); setStatus('Zone save failed: ' + (e instanceof Error ? e.message : e) + '. Your zone is still here: try Finish again.'); }
  };
  const deleteZone = async (zoneId: string) => {
    if (!id) return;
    try { await api.deleteZone(id, zoneId); reloadZones(); setStatus('Zone removed.'); }
    catch (e) { setStatus('Zone delete failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const zoneTypeLabel = (t: ZoneType) => ZONE_TYPES.find((z) => z.type === t)?.label ?? t;

  // --- #27 structures + streets authoring ---
  const reloadStructures = () => id && api.structures(id).then((r) => setStructures(r.structures)).catch(() => {});
  const reloadStreets = () => id && api.streets(id).then((r) => setStreets(r.streets)).catch(() => {});
  const anyDraw = drawing || routeDrawing || zoneDrawing || streetDrawing;
  // Import buildings/roads inside the AO boundary from OpenStreetMap (Overpass). Surfaces 502 (Overpass
  // unreachable) + 400 (no AO boundary) with a clear, actionable message; otherwise shows the raw error.
  const importOsm = async () => {
    if (!id) { setStatus('No event id — cannot import.'); return; }
    setOsmBusy(true); setStatus('Importing from OpenStreetMap…');
    try {
      const r = await api.importOsm(id, numbering);
      setStructures(r.structures); setStreets(r.streets);
      const scheme = numbering === 'streetBlock' ? 'street-address numbering' : 'sequential numbering';
      setStatus(`Imported ${r.imported.structures} structure${r.imported.structures === 1 ? '' : 's'} + ${r.imported.streets} street${r.imported.streets === 1 ? '' : 's'} from OSM (${scheme}).`);
    } catch (e) {
      const status = (e as ApiError)?.status;
      const msg = e instanceof Error ? e.message : String(e);
      if (status === 502) setStatus('OSM import failed: OpenStreetMap (Overpass) is unreachable right now — try again shortly.');
      else if (status === 400) setStatus('OSM import needs an AO boundary — draw the play-area boundary first, then import.');
      else setStatus('OSM import failed: ' + msg);
    } finally { setOsmBusy(false); }
  };
  const toggleStructurePlace = () => {
    if (structurePlacing) { setStructurePlacing(false); setStatus(''); return; }
    if (anyDraw) return;   // a boundary/route/zone/street draw owns the clicks
    setStructurePlacing(true); setStatus('Click the map to place structures (auto-numbered). Add a label first if you like.');
  };
  const renumberStructure = async (s: Structure) => {
    if (!id) return;
    const val = window.prompt('Structure number', String(s.number));
    if (val == null) return;
    const n = parseInt(val.trim(), 10);
    if (!Number.isFinite(n)) { setStatus('Number must be an integer.'); return; }
    try { await api.updateStructure(id, s.id, { number: n }); reloadStructures(); }
    catch (e) { setStatus('Renumber failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const relabelStructure = async (s: Structure) => {
    if (!id) return;
    const label = window.prompt('Structure label (leave blank to clear)', s.label ?? '');
    if (label == null) return;
    try { await api.updateStructure(id, s.id, { label: label.trim() || null }); reloadStructures(); }
    catch (e) { setStatus('Relabel failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const deleteStructure = async (sid: string) => {
    if (!id) return;
    try { await api.deleteStructure(id, sid); reloadStructures(); setStatus('Structure removed.'); }
    catch (e) { setStatus('Structure delete failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const startStreet = () => {
    if (drawing || routeDrawing || zoneDrawing || structurePlacing) return;   // one draw mode owns the clicks
    setStreetVerts([]); setStreetDrawing(true); setStatus('Click the map to add street waypoints (in order). Finish to save (needs 2+).');
  };
  const cancelStreet = () => { setStreetDrawing(false); setStreetVerts([]); setStatus(''); clearMapDraft(id); }; // PLANNING CHANGE: drop the draft
  const undoStreetVert = () => setStreetVerts((v) => v.slice(0, -1));
  const finishStreet = async () => {
    if (streetVerts.length < 2) { setStatus('A street needs at least 2 waypoints.'); return; }
    if (!streetName.trim()) { setStatus('Give the street a name first.'); return; }
    const geometry = { type: 'LineString' as const, coordinates: streetVerts.map(([lng, lat]) => [lng, lat]) };
    setStreetDrawing(false); setStreetVerts([]);
    if (!id) { setStatus('Street drawn (no event id — not persisted).'); return; }
    const drawn = streetVerts; // PLANNING CHANGE: give the street back if the save fails
    try { await api.createStreet(id, { geometry, name: streetName.trim() }); clearMapDraft(id); reloadStreets(); setStatus('Street saved.'); }
    catch (e) { setStreetVerts(drawn); setStreetDrawing(true); setStatus('Street save failed: ' + (e instanceof Error ? e.message : e) + '. Your street is still here: try Finish again.'); }
  };
  const renameStreet = async (s: Street) => {
    if (!id) return;
    const name = window.prompt('Street name', s.name);
    if (name == null || !name.trim()) return;
    try { await api.updateStreet(id, s.id, { name: name.trim() }); reloadStreets(); }
    catch (e) { setStatus('Rename failed: ' + (e instanceof Error ? e.message : e)); }
  };
  const deleteStreet = async (sid: string) => {
    if (!id) return;
    try { await api.deleteStreet(id, sid); reloadStreets(); setStatus('Street removed.'); }
    catch (e) { setStatus('Street delete failed: ' + (e instanceof Error ? e.message : e)); }
  };

  // --- WEB-5 grid config ---
  const saveGrid = async (g: GridConfig) => {
    setGrid(g);
    if (id) { try { await api.putGrid(id, g); setStatus('Grid saved.'); } catch (e) { setStatus('Grid save failed: ' + (e instanceof Error ? e.message : e)); } }
  };
  const setGridMode = (mode: GridMode) => saveGrid({ ...grid, mode });
  const setGridCell = (cellMeters: number) => saveGrid({ ...grid, cellMeters });
  const setGridPlacement = (labelPlacement: GridLabelPlacement) => saveGrid({ ...grid, labelPlacement });
  const setGridLabelSize = (labelSize: GridLabelSize) => saveGrid({ ...grid, labelSize });
  const setGridWidth = (lineWidthPx: number) => saveGrid({ ...grid, lineWidthPx });
  const setGridOpacity = (lineOpacityPct: number) => saveGrid({ ...grid, lineOpacityPct });
  // "Use SW corner of boundary" / "use current map center" as origin — else leave auto (null).
  const useBoundaryOrigin = () => {
    const sw = boundarySW(boundary);
    if (sw) saveGrid({ ...grid, originLatE7: Math.round(sw[1] * 1e7), originLonE7: Math.round(sw[0] * 1e7) });
  };
  const useCenterOrigin = () => {
    const m = map.current; if (!m) return;
    const c = m.getCenter();
    saveGrid({ ...grid, originLatE7: Math.round(c.lat * 1e7), originLonE7: Math.round(c.lng * 1e7) });
  };
  const clearOrigin = () => saveGrid({ ...grid, originLatE7: null, originLonE7: null });

  return (
    <div className="editor">
      <div className="editor-tools">
        <label>Base<select value={base} onChange={(e) => setBase(e.target.value)}>{Object.keys(bases).map((b) => <option key={b}>{b}</option>)}</select></label>

        {/* ---- AO boundary ---- */}
        <div className={panelCls('boundary')}>
          {panelHead('boundary', 'AO boundary')}
          {!drawing && <>
            <button className="sm" onClick={startDraw} disabled={routeDrawing || zoneDrawing}>{boundary ? 'Redraw boundary' : 'Draw boundary'}</button>
            {boundary && <button className="sm btn-ghost" onClick={clearBoundary} style={{ marginTop: '.4rem' }}>Clear boundary</button>}
            <div className="muted" style={{ fontSize: '.78rem', marginTop: '.4rem' }}>{boundary ? 'Play area set — outside is shaded.' : 'No boundary yet.'}</div>
          </>}
          {drawing && <>
            <div className="muted" style={{ fontSize: '.78rem' }}>Click vertices ({verts.length}). Then finish to close + save.</div>
            <div className="rowb" style={{ marginTop: '.4rem', flexWrap: 'wrap', gap: '.3rem' }}>
              <button className="sm" onClick={finishDraw} disabled={verts.length < 3}>Finish</button>
              <button className="sm btn-ghost" onClick={undoVert} disabled={!verts.length}>Undo</button>
              <button className="sm btn-ghost" onClick={cancelDraw}>Cancel</button>
            </div>
          </>}
        </div>

        {/* ---- Base layer: the owner's own imagery ("Event map"), boards W01–W04 ---- */}
        <BaseLayerPanel
          eventId={id}
          saved={eventBase}
          probePoint={basemapProbePoint}
          panelClass={panelCls('basemap')}
          head={(badge) => panelHead('basemap', 'Base layer (Event map)', badge)}
          onSaved={(b) => { setEventBase(b); if (b) setBase(EVENT_MAP); }}
          onRemoved={() => { setEventBase(null); if (base === EVENT_MAP) setBase('Satellite'); }}
        />

        {planningPanel /* PLANNING CHANGE: the trace layer panel (#1029) */}

        {/* ---- Movement routes (axis of advance) ---- */}
        <div className={panelCls('routes')}>
          {panelHead('routes', 'Movement routes')}
          {!routeDrawing && <>
            <div className="rowb" style={{ gap: '.4rem' }}>
              <input placeholder="Route label" value={routeLabel} onChange={(e) => setRouteLabel(e.target.value)} style={{ flex: 1, minWidth: 90 }} />
              <input type="color" value={routeColor} onChange={(e) => setRouteColor(e.target.value)} title="route color" style={{ padding: 0, width: 30, height: 28 }} />
            </div>
            <button className="sm" onClick={startRoute} disabled={drawing || zoneDrawing} style={{ marginTop: '.4rem' }}>Draw route</button>
            <div className="muted" style={{ fontSize: '.78rem', marginTop: '.4rem' }}>{routes.length ? `${routes.length} route${routes.length > 1 ? 's' : ''} — arrowhead marks the advance.` : 'No routes yet.'}</div>
          </>}
          {routeDrawing && <>
            <div className="muted" style={{ fontSize: '.78rem' }}>Click waypoints ({routeVerts.length}). Finish to save (needs 2+).</div>
            <div className="rowb" style={{ marginTop: '.4rem', flexWrap: 'wrap', gap: '.3rem' }}>
              <button className="sm" onClick={finishRoute} disabled={routeVerts.length < 2}>Finish</button>
              <button className="sm btn-ghost" onClick={undoRouteVert} disabled={!routeVerts.length}>Undo</button>
              <button className="sm btn-ghost" onClick={cancelRoute}>Cancel</button>
            </div>
          </>}
          {!!routes.length && <ul className="poi-list" style={{ marginTop: '.5rem' }}>
            {routes.map((r) => (
              <li key={r.wireId} style={{ flexWrap: 'wrap' }}>
                <span style={{ color: hexColor(r.color) }}>━</span>
                <span className="grow" onClick={() => renameRoute(r.wireId, r.label)} style={{ cursor: 'pointer' }} title="rename">{r.label}</span>
                <span className="muted">{r.points.length} pts</span>
                <input type="color" value={hexColor(r.color)} onChange={(e) => recolorRoute(r.wireId, e.target.value)} title="recolor" style={{ padding: 0, width: 26, height: 22 }} />
                <a onClick={() => deleteRoute(r.wireId)}>✕</a>
              </li>
            ))}
          </ul>}
        </div>

        {/* ---- Out-of-play / tactical zones ---- */}
        <div className={panelCls('zones')}>
          {panelHead('zones', 'Zones')}
          {!zoneDrawing && <>
            <label>Type
              <select value={zoneType} onChange={(e) => pickZoneType(e.target.value as ZoneType)}>
                {ZONE_TYPES.map((z) => <option key={z.type} value={z.type}>{z.label}</option>)}
              </select></label>
            <div className="rowb" style={{ gap: '.4rem', marginTop: '.4rem', alignItems: 'center' }}>
              <label style={{ flexDirection: 'row', alignItems: 'center', gap: '.3rem' }}>Fill
                <input type="color" value={zoneColor} onChange={(e) => setZoneColor(e.target.value)} title="fill color" style={{ padding: 0, width: 30, height: 28 }} /></label>
              <label style={{ flexDirection: 'row', alignItems: 'center', gap: '.3rem' }}>Opacity
                <input type="range" min={0} max={100} step={5} value={zoneOpacity} onChange={(e) => setZoneOpacity(Number(e.target.value))} style={{ width: 70 }} /><span className="muted">{zoneOpacity}%</span></label>
            </div>
            <input placeholder="Zone label (optional)" value={zoneLabel} onChange={(e) => setZoneLabel(e.target.value)} style={{ marginTop: '.4rem' }} />
            <button className="sm" onClick={startZone} disabled={drawing || routeDrawing} style={{ marginTop: '.4rem' }}>Draw zone</button>
            <div className="muted" style={{ fontSize: '.78rem', marginTop: '.4rem' }}>{zones.length ? `${zones.length} zone${zones.length > 1 ? 's' : ''}.` : 'No zones yet.'}</div>
          </>}
          {zoneDrawing && <>
            <div className="muted" style={{ fontSize: '.78rem' }}>Click vertices ({zoneVerts.length}). Finish to close + save (needs 3+).</div>
            <div className="rowb" style={{ marginTop: '.4rem', flexWrap: 'wrap', gap: '.3rem' }}>
              <button className="sm" onClick={finishZone} disabled={zoneVerts.length < 3}>Finish</button>
              <button className="sm btn-ghost" onClick={undoZoneVert} disabled={!zoneVerts.length}>Undo</button>
              <button className="sm btn-ghost" onClick={cancelZone}>Cancel</button>
            </div>
          </>}
          {!!zones.length && <ul className="poi-list" style={{ marginTop: '.5rem' }}>
            {zones.map((z) => (
              <li key={z.id} style={{ flexWrap: 'wrap' }}>
                <span aria-hidden style={{ width: 14, height: 14, borderRadius: 3, background: hex(z.fillColorRgb), border: '1px solid rgba(255,255,255,.6)', flex: '0 0 auto' }} />
                <span className="grow">{z.label?.trim() || zoneTypeLabel(z.type)}</span>
                <span className="muted">{zoneTypeLabel(z.type)} · {z.fillOpacityPct}%</span>
                <a onClick={() => deleteZone(z.id)}>✕</a>
              </li>
            ))}
          </ul>}
        </div>

        {/* ---- Structures + streets (#27) ---- */}
        <div className={panelCls('structures')}>
          {panelHead('structures', <>Structures &amp; streets</>)}
          <div style={{ display: 'flex', gap: '.4rem', alignItems: 'center', flexWrap: 'wrap' }}>
            <button className="sm" onClick={importOsm} disabled={osmBusy || !boundary} title={boundary ? 'Import buildings + roads inside the AO from OpenStreetMap' : 'Draw an AO boundary first'}>
              {osmBusy ? 'Importing…' : 'Import from OSM'}</button>
            <label style={{ fontSize: '.75rem', display: 'flex', gap: '.3rem', alignItems: 'center' }} title="How building numbers are assigned on import">
              Numbering:
              <select value={numbering} onChange={(e) => setNumbering(e.target.value as 'sequential' | 'streetBlock')} disabled={osmBusy}>
                <option value="streetBlock">Street address (odd/even by side)</option>
                <option value="sequential">Sequential (1, 2, 3…)</option>
              </select>
            </label>
          </div>
          {!boundary && <div className="muted" style={{ fontSize: '.75rem', marginTop: '.3rem' }}>Draw an AO boundary to enable OSM import.</div>}

          {/* structures: click-to-place, auto-numbered */}
          <div className="rowb" style={{ gap: '.4rem', marginTop: '.6rem' }}>
            <input placeholder="Structure label (optional)" value={structureLabel} onChange={(e) => setStructureLabel(e.target.value)} style={{ flex: 1, minWidth: 90 }} />
          </div>
          <button className={'sm' + (structurePlacing ? '' : ' btn-ghost')} onClick={toggleStructurePlace} disabled={anyDraw && !structurePlacing} style={{ marginTop: '.4rem' }}>
            {structurePlacing ? 'Stop placing structures' : 'Add structures (click map)'}</button>
          <div className="muted" style={{ fontSize: '.78rem', marginTop: '.3rem' }}>{structures.length ? `${structures.length} structure${structures.length > 1 ? 's' : ''}.` : 'No structures yet.'}</div>
          {!!structures.length && <ul className="poi-list" style={{ marginTop: '.4rem' }}>
            {structures.map((s) => (
              <li key={s.id} style={{ flexWrap: 'wrap' }}>
                <span className="structure-badge" style={{ position: 'static' }}>{s.number}</span>
                <span className="grow">{s.label?.trim() || <span className="muted">(no label)</span>}</span>
                <span className="tag">{s.source}</span>
                <a onClick={() => renumberStructure(s)} title="renumber">#</a>
                <a onClick={() => relabelStructure(s)} title="rename">✎</a>
                <a onClick={() => deleteStructure(s.id)} title="delete">✕</a>
              </li>
            ))}
          </ul>}

          {/* streets: draw a line + name */}
          {!streetDrawing && <>
            <div className="rowb" style={{ gap: '.4rem', marginTop: '.6rem' }}>
              <input placeholder="Street name" value={streetName} onChange={(e) => setStreetName(e.target.value)} style={{ flex: 1, minWidth: 90 }} />
            </div>
            <button className="sm" onClick={startStreet} disabled={drawing || routeDrawing || zoneDrawing || structurePlacing} style={{ marginTop: '.4rem' }}>Draw street</button>
          </>}
          {streetDrawing && <>
            <div className="muted" style={{ fontSize: '.78rem', marginTop: '.4rem' }}>Click waypoints ({streetVerts.length}). Finish to save (needs 2+).</div>
            <div className="rowb" style={{ marginTop: '.4rem', flexWrap: 'wrap', gap: '.3rem' }}>
              <button className="sm" onClick={finishStreet} disabled={streetVerts.length < 2}>Finish</button>
              <button className="sm btn-ghost" onClick={undoStreetVert} disabled={!streetVerts.length}>Undo</button>
              <button className="sm btn-ghost" onClick={cancelStreet}>Cancel</button>
            </div>
          </>}
          <div className="muted" style={{ fontSize: '.78rem', marginTop: '.3rem' }}>{streets.length ? `${streets.length} street${streets.length > 1 ? 's' : ''}.` : 'No streets yet.'}</div>
          {!!streets.length && <ul className="poi-list" style={{ marginTop: '.4rem' }}>
            {streets.map((s) => (
              <li key={s.id} style={{ flexWrap: 'wrap' }}>
                <span aria-hidden style={{ color: STREET_TINT }}>━</span>
                <span className="grow" onClick={() => renameStreet(s)} style={{ cursor: 'pointer' }} title="rename">{s.name}</span>
                <span className="muted">{s.geometry?.coordinates?.length ?? 0} pts</span>
                <span className="tag" title={s.source === 'Osm' ? 'imported from OpenStreetMap' : 'drawn by hand'}>{s.source}</span>
                <a onClick={() => deleteStreet(s.id)} title="delete">✕</a>
              </li>
            ))}
          </ul>}
        </div>

        {/* ---- Grid overlay ---- */}
        <div className={panelCls('grid')}>
          {panelHead('grid', 'Grid overlay')}
          <label>Mode
            <select value={grid.mode} onChange={(e) => setGridMode(e.target.value as GridMode)}>
              <option value="None">Off</option>
              <option value="Simple">Simple (A1, B2…)</option>
              <option value="Military">Military (MGRS-style, basic)</option>
            </select></label>
          <label style={{ marginTop: '.4rem' }}>Cell size (m)
            <input type="number" min={5} step={5} value={grid.cellMeters}
              onChange={(e) => setGridCell(Math.max(0, Number(e.target.value)))} /></label>
          {grid.mode !== 'None' && <>
            <label style={{ marginTop: '.4rem' }}>Label placement
              <select value={grid.labelPlacement ?? 'Cell'} onChange={(e) => setGridPlacement(e.target.value as GridLabelPlacement)}>
                <option value="Cell">In cell (center)</option>
                <option value="Corner">Cell corner (top-left)</option>
                <option value="Edge">Edge only (chart margins)</option>
              </select></label>
            <label style={{ marginTop: '.4rem' }}>Label size
              <select value={grid.labelSize ?? 'Medium'} onChange={(e) => setGridLabelSize(e.target.value as GridLabelSize)}>
                <option value="Small">Small</option>
                <option value="Medium">Medium</option>
                <option value="Large">Large</option>
              </select></label>
            <label style={{ marginTop: '.4rem' }}>Line color
              <select value={gridColor} onChange={(e) => setGridColor(e.target.value as 'white' | 'black')}>
                <option value="white">White (dark terrain)</option>
                <option value="black">Black (light / printed)</option>
              </select></label>
            <label style={{ marginTop: '.4rem' }}>Line thickness ({grid.lineWidthPx ?? 2}px)
              <input type="range" min={1} max={8} step={1} value={grid.lineWidthPx ?? 2}
                onChange={(e) => setGridWidth(Number(e.target.value))} /></label>
            <label style={{ marginTop: '.4rem' }}>Line opacity ({grid.lineOpacityPct ?? 55}%)
              <input type="range" min={0} max={100} step={5} value={grid.lineOpacityPct ?? 55}
                onChange={(e) => setGridOpacity(Number(e.target.value))} /></label>
          </>}
          <div className="muted" style={{ fontSize: '.75rem', marginTop: '.4rem' }}>
            Origin: {grid.originLatE7 != null ? `${(grid.originLatE7 / 1e7).toFixed(4)}, ${(grid.originLonE7! / 1e7).toFixed(4)}` : 'auto (boundary SW / map center)'}
          </div>
          <div className="rowb" style={{ marginTop: '.3rem', flexWrap: 'wrap', gap: '.3rem' }}>
            <button className="sm btn-ghost" onClick={useBoundaryOrigin} disabled={!boundary}>SW of boundary</button>
            <button className="sm btn-ghost" onClick={useCenterOrigin}>Map center</button>
            <button className="sm btn-ghost" onClick={clearOrigin} disabled={grid.originLatE7 == null}>Auto</button>
          </div>
        </div>

        {/* ---- Export / print ---- */}
        <div className={panelCls('export')}>
          {panelHead('export', 'Export / print')}
          <div className="muted" style={{ fontSize: '.75rem', marginBottom: '.4rem' }}>
            Toggle layers to include, then export. KMZ is a geo-located overlay you can drop into Google Earth.
          </div>
          {EXPORT_LAYERS.map((l) => (
            <label key={l.key} style={{ flexDirection: 'row', alignItems: 'center', gap: '.4rem', fontSize: '.82rem' }}>
              <input type="checkbox" checked={exportLayers[l.key] !== false}
                onChange={(e) => setExportLayers((s) => ({ ...s, [l.key]: e.target.checked }))} />
              {l.name}
            </label>
          ))}
          <div className="rowb" style={{ gap: '.4rem', marginTop: '.5rem', flexWrap: 'wrap' }}>
            <button className="sm" title="High-resolution PNG of the shown layers, for printing"
              onClick={() => { if (map.current && el.current) exportMapPng(map.current, el.current, 3, `ao-map-${new Date().toISOString().slice(0, 10)}.png`); }}>Export PNG</button>
            <button className="sm" title="Geo-located KMZ (the map image as a ground overlay) for Google Earth / GIS"
              onClick={() => { if (map.current && el.current) exportMapKmz(map.current, el.current, 3, `ao-map-${new Date().toISOString().slice(0, 10)}.kmz`, 'AO Map'); }}>Export KMZ</button>
          </div>
        </div>

        {/* ---- Objectives / POIs ---- */}
        <div className={panelCls('pois')}>
          {panelHead('pois', 'Objectives & POIs')}
          {/*
            T-19. These POIs have always been a local draft — the code says so in three places and the
            UI said so in none, so a leader could spend a planning session placing objectives here and
            lose all of it on a refresh with no warning at any point. Labelling rather than persisting is
            the deliberate call: Gameplan already owns real objectives, and making this panel write them
            too would give the same concept two sources of truth and two ways to disagree mid-game.
          */}
          {/* PLANNING CHANGE: points are saved in Planning, with who sees them. */}
          <div className="field">
            <span>Who sees the next point or zone</span>
            <select aria-label="Who sees it" value={audience} onChange={(e) => setAudience(e.target.value)}>
              <option value="Faction">Everyone on the side</option>
              {units.map((u) => <option key={u.id} value={`${u.kind}:${u.id}`}>{u.kind === 'Squad' ? `Squad ${u.name}` : u.name}</option>)}
              <option value="Leaders">Leaders (stays in Planning)</option>
            </select>
            <span className="muted">Everyone on the side, a platoon or a squad. "Leaders" stays in Planning and is never sent.</span>
          </div>
          <div className="palette">{ICONS.map((i) => <button key={i.type} className={'ico' + (i.type === icon.type ? ' sel' : '')} onClick={() => setIcon(i)} title={i.type}>{i.glyph}</button>)}</div>
        {icon.type === 'OBJECTIVE' ? (
          <div className="field">
            <span>Objective name (optional)</span>
            <input placeholder="e.g. North Bunker" value={objName} onChange={(e) => setObjName(e.target.value)} />
            <span style={{ marginTop: '.4rem' }}>Objective state</span>
            <div className="rowb" style={{ flexWrap: 'wrap', gap: '.3rem' }}>
              {OBJECTIVE_STATES.map((s) => {
                const active = (parseInt(color.slice(1), 16) & 0xffffff) === s.color;
                return <button key={s.name} className={'btn-sm' + (active ? ' sel' : '')} style={{ background: s.hex, color: '#fff', opacity: active ? 1 : .7, outline: active ? '2px solid #fff' : 'none' }} onClick={() => setColor(s.hex)}>{s.name}</button>;
              })}
            </div>
          </div>
        ) : (
          <label>Color<input type="color" value={color} onChange={(e) => setColor(e.target.value)} /></label>
        )}
        <div className="field"><span>Affiliation</span>
          <div className="palette">{AFFILIATIONS.map((a) => (
            <button key={a.name} className={'ico' + (a.name === affiliation ? ' sel' : '')} title={a.name}
              onClick={() => setAffiliation(a.name)}
              style={{ borderColor: a.hex, boxShadow: a.name === affiliation ? `0 0 0 2px ${a.hex}` : undefined }}>
              <span style={{ display: 'inline-block', width: 12, height: 12, borderRadius: '50%', background: a.hex }} /></button>
          ))}</div></div>
        <div className="muted" style={{ fontSize: '.8rem' }}>{drawing ? 'Drawing boundary — POI placement paused.' : routeDrawing ? 'Drawing route — POI placement paused.' : zoneDrawing ? 'Drawing zone — POI placement paused.' : streetDrawing ? 'Drawing street — POI placement paused.' : structurePlacing ? 'Placing structures — POI placement paused.' : <>Click the map to place <b>{icon.type}</b>{icon.type === 'OBJECTIVE' ? <> ({objectiveStateName(parseInt(color.slice(1), 16))})</> : null}.</>}</div>
        <button onClick={exportJson} disabled={!pois.length}>Export GeoJSON-ish</button>
        {status && <div className="ok" style={{ fontSize: '.8rem' }}>{status}</div>}
        <ul className="poi-list">{pois.map((p) => (
          <li key={p.id} style={{ flexWrap: 'wrap' }}>
            <span style={{ color: p.objective ? '#fff' : hex(p.color), background: p.objective ? hex(p.color) : undefined, borderRadius: p.objective ? 4 : undefined, padding: p.objective ? '0 .25rem' : undefined }}>{p.glyph}</span> {p.objective ? (p.name?.trim() || p.type) : p.type}
            {p.objective && <span className="tag obj">{objectiveStateName(p.color)}</span>}
            <span className="muted">{audienceLabel(p, units)}</span>{/* PLANNING CHANGE: who sees it, not the coordinates */}
            <span aria-hidden title={`affiliation: ${p.affiliation}`} style={{ width: 12, height: 12, borderRadius: '50%', background: affiliationRingHex(p.affiliation), border: '1px solid rgba(255,255,255,.5)', flex: '0 0 auto' }} />
            <select value={p.affiliation} onChange={(e) => setPoiAffiliation(p.id, e.target.value as AffiliationName)} title="affiliation" style={{ width: 'auto', padding: '0 .15rem', fontSize: '.75rem' }}>
              {AFFILIATIONS.map((a) => <option key={a.name} value={a.name}>{a.name}</option>)}
            </select>
            {p.objective && <a onClick={() => renameObjectiveLocal(p.id)} title="rename">✎</a>}<a onClick={() => removePoi(p.id)}>✕</a>
            {p.objective && <div className="rowb" style={{ flexBasis: '100%', flexWrap: 'wrap', gap: '.3rem', marginTop: '.3rem' }}>
              {OBJECTIVE_STATES.map((s) => {
                const active = (p.color & 0xffffff) === s.color;
                return <button key={s.name} className={'btn-sm' + (active ? ' sel' : '')} style={{ background: s.hex, color: '#fff', opacity: active ? 1 : .7, outline: active ? '2px solid #fff' : 'none' }} onClick={() => setPoiState(p.id, s.color)}>{s.name}</button>;
              })}
            </div>}
          </li>
        ))}</ul>
        </div>
      </div>
      <div className={resizing ? 'editor-resizer dragging' : 'editor-resizer'} onMouseDown={startResize}
        role="separator" aria-orientation="vertical" title="Drag to resize the tools sidebar" />
      <div className="editor-map" ref={el} />
    </div>
  );
}
