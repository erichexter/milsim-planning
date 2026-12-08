/**
 * MP1, the side's map at a glance (#1027): the API's shapes and the words the page puts on them.
 *
 * The pack numbers come from the API, which runs Tracking's own arithmetic (MapPackService). This
 * file only formats them, so the number a leader reads here is the one players see in Tracking.
 */

export interface PackEstimate {
  tiles: number
  bytes: number
  warn: boolean
  topZoomDropped: boolean
  effectiveMaxZoom: number
}

export interface TileTestResult {
  passed: boolean
  at: string
  minZoom: number
  maxZoom: number
  error: string | null
}

export interface MapSummary {
  hasAo: boolean
  areaKm2: number
  baseLayer: 'Satellite' | 'Event map'
  minZoom: number
  maxZoom: number
  minZoomAllowed: number
  maxZoomAllowed: number
  pack: PackEstimate | null
  tileTest: TileTestResult | null
  gridMode: 'None' | 'Simple' | 'Military'
  points: number
  zones: number
  leadersOnly: number
  routes: number
}

export interface MapResource {
  id: string
  externalUrl: string | null
  instructions: string | null
  friendlyName: string | null
  contentType: string | null
  order: number
  isFile: boolean
  sizeBytes: number | null
  /** Squad leaders and up only (MP1, #1248). The API leaves these out for a plain player. */
  leadersOnly: boolean
}

/** What a phone downloads: Tracking shows decimal megabytes (OfflineTiles approxMb), so this does too. */
export function sizeWords(bytes: number): string {
  const mb = bytes / 1_000_000
  if (mb < 1) return `${Math.max(1, Math.round(bytes / 1000))} KB`
  if (mb < 10) return `${mb.toFixed(1)} MB`
  if (mb < 1000) return `${Math.round(mb)} MB`
  return `${(mb / 1000).toFixed(1)} GB`
}

const count = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString('en-US')} ${n === 1 ? one : many}`

/** "13 – 16 · ≈ 30 tiles, about 1.5 MB per phone", the board's Zoom range line. */
export function packLine(s: Pick<MapSummary, 'minZoom' | 'maxZoom' | 'pack'>): string {
  const range = `${s.minZoom} – ${s.maxZoom}`
  if (!s.pack) return range
  return `${range} · ≈ ${count(s.pack.tiles, 'tile')}, about ${sizeWords(s.pack.bytes)} per phone`
}

/** "Satellite · test passed (13, 16)", or what failed, or that it has not run. */
export function baseLayerLine(s: Pick<MapSummary, 'baseLayer' | 'tileTest'>): string {
  const t = s.tileTest
  if (!t) return `${s.baseLayer} · not tested yet`
  if (t.passed) return `${s.baseLayer} · test passed (${t.minZoom}, ${t.maxZoom})`
  return `${s.baseLayer} · test failed. ${t.error ?? ''}`.trim()
}

/** "9 points, 2 zones · 1 leaders-only item stays in Planning". */
export function featuresLine(s: Pick<MapSummary, 'points' | 'zones' | 'leadersOnly'>): string {
  const base = `${count(s.points, 'point')}, ${count(s.zones, 'zone')}`
  if (s.leadersOnly === 0) return base
  return `${base} · ${s.leadersOnly} leaders-only ${s.leadersOnly === 1 ? 'item stays' : 'items stay'} in Planning`
}

export function gridLine(mode: MapSummary['gridMode']): string {
  if (mode === 'Military') return 'Military grid (MGRS-style)'
  if (mode === 'Simple') return 'Simple grid'
  return 'No grid'
}

const TYPES: Record<string, string> = {
  'application/pdf': 'PDF',
  'image/png': 'PNG',
  'image/jpeg': 'JPG',
  'image/gif': 'GIF',
  'application/vnd.google-earth.kmz': 'KMZ',
  'application/vnd.google-earth.kml+xml': 'KML',
  'application/zip': 'ZIP',
}

/** The type the API accepts for a picked file. Browsers often leave KMZ and KML untyped, so the extension decides. */
export function uploadType(file: { name: string; type: string }): string | null {
  if (file.type && TYPES[file.type]) return file.type
  const ext = file.name.toLowerCase().split('.').pop() ?? ''
  const byExt: Record<string, string> = {
    pdf: 'application/pdf',
    png: 'image/png',
    jpg: 'image/jpeg',
    jpeg: 'image/jpeg',
    gif: 'image/gif',
    kmz: 'application/vnd.google-earth.kmz',
    kml: 'application/vnd.google-earth.kml+xml',
    zip: 'application/zip',
  }
  return byExt[ext] ?? null
}

/** "PDF · 4.2 MB", "Link · caltopo.com", or "PDF · upload did not finish". */
export function resourceLine(r: MapResource): string {
  if (!r.isFile) {
    let host = ''
    try {
      host = new URL(r.externalUrl ?? '').host
    } catch {
      host = r.externalUrl ?? ''
    }
    return `Link · ${host}`
  }
  const type = (r.contentType && TYPES[r.contentType]) || 'File'
  return r.sizeBytes == null ? `${type} · upload did not finish` : `${type} · ${sizeWords(r.sizeBytes)}`
}

// ── The preview: Satellite tiles with the AO drawn over them, no map library ──────────────────

export const PREVIEW_TILES = 'https://tiles.hexception.com/usgs/imagery'

export interface Preview {
  z: number
  tiles: { key: string; href: string; x: number; y: number }[]
  ring: string
}

const worldPx = (lon: number, lat: number, z: number): [number, number] => {
  const scale = 256 * 2 ** z
  const r = (Math.max(-85.05112878, Math.min(85.05112878, lat)) * Math.PI) / 180
  return [((lon + 180) / 360) * scale, ((1 - Math.asinh(Math.tan(r)) / Math.PI) / 2) * scale]
}

/**
 * The Satellite tiles and the AO outline for a width × height preview, at the highest zoom (up to
 * 16, Tracking's satellite ceiling) where the AO plus a margin fits. The result is drawn in one SVG
 * with this viewBox, so it scales to any width.
 */
export function preview(ring: [number, number][], width: number, height: number): Preview | null {
  if (ring.length < 3) return null
  const lons = ring.map((p) => p[0])
  const lats = ring.map((p) => p[1])
  const west = Math.min(...lons), east = Math.max(...lons), south = Math.min(...lats), north = Math.max(...lats)
  let z = 16
  for (; z > 1; z--) {
    const [x0, y0] = worldPx(west, north, z)
    const [x1, y1] = worldPx(east, south, z)
    if ((x1 - x0) * 1.25 <= width && (y1 - y0) * 1.25 <= height) break
  }
  const [cx, cy] = worldPx((west + east) / 2, (south + north) / 2, z)
  const ox = cx - width / 2, oy = cy - height / 2
  const tiles: Preview['tiles'] = []
  const last = 2 ** z - 1
  for (let tx = Math.floor(ox / 256); tx <= Math.floor((ox + width) / 256); tx++) {
    for (let ty = Math.floor(oy / 256); ty <= Math.floor((oy + height) / 256); ty++) {
      if (tx < 0 || ty < 0 || tx > last || ty > last) continue
      tiles.push({ key: `${z}/${ty}/${tx}`, href: `${PREVIEW_TILES}/${z}/${ty}/${tx}`, x: tx * 256 - ox, y: ty * 256 - oy })
    }
  }
  const pts = ring.map(([lon, lat]) => {
    const [px, py] = worldPx(lon, lat, z)
    return `${(px - ox).toFixed(1)},${(py - oy).toFixed(1)}`
  })
  return { z, tiles, ring: pts.join(' ') }
}
