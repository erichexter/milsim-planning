/* VENDORED from erichexter/airsoft-app@10db35a (10db35ac4af13f4dfe63051d8d21a9db4ebb96a0): apps/web/src/map/basemaps.ts
 * Copied for Planning's map editor (#1028) until Tracking publishes it as a package (#1045, #1046).
 * Every change for Planning is marked PLANNING CHANGE; everything else is Tracking's code as it was.
 * Do not fix things here: fix them in airsoft-app, then copy again. */
import type { StyleSpecification } from 'maplibre-gl';

// The basemaps the Editor and Gameplan maps offer — one definition, so the two pages cannot drift.
//
// Every basemap comes from OUR tile host (deploy/tiles/README.md): a Protomaps vector style for streets
// (OSM data) and USGS The National Map imagery and topo through our cache. No OpenStreetMap or Esri
// tile server is used: the OSMF tile policy forbids app use of its servers, and Esri's terms do not
// allow keyless use (basemaps.test.ts fails the build if either comes back). The Android app uses the
// same URLs (MapStyles.kt).
//
// Streets is the host's style URL, not a style built here: MapLibre GL JS lets the style's own source
// attribution ("© OpenStreetMap contributors, Protomaps") win over the TileJSON's, and the host writes
// its own base into the style, glyphs and sprites.
//
// FIELD KIT. When the command center is served by an offline Field Kit box (deploy/fieldkit), there is
// no internet: every remote tile URL below would render a blank map. The box packs USGS imagery and
// topo (public domain) and serves them from its own origin at `<tiles>/usgs-imagery/{z}/{x}/{y}` and
// `<tiles>/usgs-topo/{z}/{x}/{y}`. The Field Kit build sets VITE_FIELDKIT_TILES (to "/tiles"), and
// then Satellite, USGS Imagery and USGS Topo draw the box's tiles. Streets stays on the tile host (the
// box carries no vector tiles). maxzoom 16 on the box sources matches what the pack script fetches;
// MapLibre over-zooms past it instead of requesting tiles the box does not have.

/** The BLUFOR tile host. The one place its base URL is written. */
export const TILE_BASE = 'https://tiles.hexception.com';

export const STREETS_STYLE = `${TILE_BASE}/styles/light.json`;
export const STREETS_DARK_STYLE = `${TILE_BASE}/styles/dark.json`;
/** USGS templates are ArcGIS order (`{z}/{y}/{x}`), as the proxy serves them. */
export const USGS_IMAGERY = `${TILE_BASE}/usgs/imagery/{z}/{y}/{x}`;
export const USGS_TOPO = `${TILE_BASE}/usgs/topo/{z}/{y}/{x}`;
/** Our USGS proxy answers 404 above z16, so the sources cap here and MapLibre over-zooms. */
export const USGS_MAX_ZOOM = 16;
const USGS_ATTRIBUTION = '<a href="https://www.usgs.gov/programs/national-geospatial-program/national-map">USGS The National Map</a>';

/** Max zoom the Field Kit pack script fetches by default (deploy/fieldkit/scripts/pack-tiles.py). */
export const FIELDKIT_MAX_ZOOM = 16;

/** A style object, or the URL of one (the vector streets styles). */
export type Basemap = StyleSpecification | string;

function raster(id: string, tiles: string, attribution: string, maxzoom: number): StyleSpecification {
  return {
    version: 8,
    sources: { [id]: { type: 'raster', tiles: [tiles], tileSize: 256, attribution, maxzoom } },
    layers: [{ id, type: 'raster', source: id }],
  };
}

/** The basemap set. `fieldKitTiles` is the box's tile root (e.g. "/tiles"), or undefined when online. */
export function basemaps(fieldKitTiles?: string): Record<string, Basemap> {
  const kit = fieldKitTiles?.replace(/\/+$/, '');
  if (kit) {
    const imagery = `${kit}/usgs-imagery/{z}/{x}/{y}`;
    const topo = `${kit}/usgs-topo/{z}/{x}/{y}`;
    const credit = 'USGS The National Map (Field Kit)';
    return {
      Satellite: raster('imagery', imagery, credit, FIELDKIT_MAX_ZOOM),
      Streets: STREETS_STYLE,
      'USGS Imagery': raster('usgs', imagery, credit, FIELDKIT_MAX_ZOOM),
      'USGS Topo': raster('topo', topo, credit, FIELDKIT_MAX_ZOOM),
      'Streets (dark)': STREETS_DARK_STYLE,
    };
  }
  return {
    Satellite: raster('imagery', USGS_IMAGERY, USGS_ATTRIBUTION, USGS_MAX_ZOOM),
    Streets: STREETS_STYLE,
    'USGS Imagery': raster('usgs', USGS_IMAGERY, USGS_ATTRIBUTION, USGS_MAX_ZOOM),
    'USGS Topo': raster('topo', USGS_TOPO, USGS_ATTRIBUTION, USGS_MAX_ZOOM),
    'Streets (dark)': STREETS_DARK_STYLE,
  };
}

/** The chip/option name of the owner-supplied event basemap. */
export const EVENT_MAP = 'Event map';

/**
 * Tile templates for an event basemap. MapLibre has no `{s}` placeholder, so a subdomain template
 * becomes one URL per subdomain (a, b, c), which MapLibre spreads requests across.
 */
export function eventTiles(tileUrl: string): string[] {
  return tileUrl.includes('{s}') ? ['a', 'b', 'c'].map((s) => tileUrl.split('{s}').join(s)) : [tileUrl];
}

/** The raster style for an owner-supplied event basemap (`EventBasemap` from ao-config). */
export function eventBasemap(b: { tileUrl: string; attribution: string; minZoom: number; maxZoom: number }): StyleSpecification {
  return {
    version: 8,
    sources: { event: { type: 'raster', tiles: eventTiles(b.tileUrl), tileSize: 256, attribution: b.attribution, minzoom: b.minZoom, maxzoom: b.maxZoom } },
    layers: [{ id: 'event', type: 'raster', source: 'event' }],
  };
}

/** The basemap set with the event's own map first, when the event has one (the pages default to it). */
export function withEventMap(b: Parameters<typeof eventBasemap>[0] | null | undefined, set: Record<string, Basemap> = BASES): Record<string, Basemap> {
  /* PLANNING CHANGE: Planning's page security (CSP) allows map tiles from tiles.hexception.com only,
   * and a leader's own tile URL can be any host, so Planning saves the event map but never offers it
   * as a base to show. Tracking shows it. */
  void b;
  return set;
}

/**
 * Whether a layer of the current style belongs to the basemap (and not to our own overlays): the
 * rasters, the vector style's background, and every layer drawn from its `protomaps` source.
 */
export function isBasemapLayer(layer: { type: string; source?: unknown }): boolean {
  return layer.type === 'raster' || layer.type === 'background' || layer.source === 'protomaps';
}

/** The set for THIS build: Field Kit tiles when VITE_FIELDKIT_TILES was set at build time. */
export const BASES = basemaps(import.meta.env.VITE_FIELDKIT_TILES as string | undefined);
