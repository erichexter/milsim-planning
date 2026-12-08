import type { GeoPolygon, GridConfig } from '@/vendor/map-editor/api'

/** A point as the API gives it to a player (MP3, #1030): already filtered by audience on the server. */
export interface PlayerPoi {
  wireId: number
  icon: string
  color: number
  affiliation: string
  latE7: number
  lonE7: number
  radiusM: number
  objective: boolean
  name: string | null
}

export interface PlayerZone {
  id: string
  type: string
  polygon: GeoPolygon
  fillColorRgb: number
  fillOpacityPct: number
  label: string | null
}

export interface PlayerMapView {
  boundary: GeoPolygon | null
  grid: GridConfig
  pois: PlayerPoi[]
  zones: PlayerZone[]
}

/** One row of the side's map files (the MP1 list, read-only here). */
export interface MapFile {
  id: string
  externalUrl: string | null
  friendlyName: string | null
  contentType: string | null
  isFile: boolean
  /** Only a squad leader and up ever gets one of these: the API leaves them out for a plain player. */
  leadersOnly?: boolean
}

/*
 * IN-APP BROWSERS CANNOT SAVE A FILE. Facebook's, Instagram's and Messenger's browsers drop a
 * download, and that is where most players open the link. The board shows "Open in Safari or
 * Chrome" only there (README: it "appears only to save a file"), so a player in a real browser
 * is not told to leave it.
 */
const IN_APP = /FBAN|FBAV|FB_IAB|FBIOS|Instagram|Messenger|Line\//i

export function isInAppBrowser(userAgent: string): boolean {
  return IN_APP.test(userAgent)
}

/** "PDF", "PNG", "KMZ · for Google Earth", or "Link", from the content type and the name. */
export function fileKind(f: MapFile): string {
  if (!f.isFile) return 'Link'
  const ext = (f.friendlyName ?? '').split('.').pop()?.toLowerCase() ?? ''
  if (ext === 'kmz' || ext === 'kml' || f.contentType?.includes('google-earth')) return `${ext.toUpperCase() || 'KMZ'} · for Google Earth`
  if (f.contentType === 'application/pdf' || ext === 'pdf') return 'PDF'
  const sub = f.contentType?.startsWith('image/') ? f.contentType.slice(6) : ext
  return sub ? sub.replace('jpeg', 'jpg').toUpperCase() : 'File'
}
