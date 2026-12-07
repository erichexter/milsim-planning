/*
 * MapLibre for Planning's strict page security (CSP), #1028.
 *
 * The normal MapLibre build starts its web worker from a blob: URL, which Planning's CSP refuses
 * (no blob:, no 'unsafe-inline'; BUILD-PLAN risk 3). MapLibre's CSP build instead loads the worker
 * from a file, and Vite serves that file from Planning's own origin, which 'self' already allows.
 * So the map works without widening the policy beyond the one tile host.
 */
import maplibregl from 'maplibre-gl/dist/maplibre-gl-csp'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-csp-worker.js?url'

maplibregl.setWorkerUrl(workerUrl)

export default maplibregl
