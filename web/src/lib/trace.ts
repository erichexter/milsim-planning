import { API_BASE } from '@/lib/api'
import { readSession } from '@/lib/session'

/** The trace layer as the API gives it (#1029). */
export interface TraceLayer {
  id: string
  fileName: string
  contentType: string
  status: 'converting' | 'needsPins' | 'tiling' | 'ready' | 'failed'
  error: string | null
  imageWidth: number
  imageHeight: number
  pins: { x: number; y: number; latE7: number; lonE7: number }[]
  opacityPct: number
  minZoom: number
  maxZoom: number
  corners: [number, number][] | null
  version: number
  planningOnly: true
  sendsToTracking: false
}

/** Planning's own tile requests carry the session; MapLibre fetches them, so it is told how. */
export function planningTransformRequest(url: string) {
  return url.startsWith(`${window.location.origin}${API_BASE}/`)
    ? { url, headers: { Authorization: `Bearer ${readSession()?.token ?? ''}` } }
    : undefined
}

