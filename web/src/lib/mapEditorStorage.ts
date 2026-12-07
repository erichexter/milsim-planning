import type { MapEditorStorage } from '@erichexter/map-editor'
import { api } from '@/vendor/map-editor/api'

/*
 * PLANNING'S STORAGE FOR THE SHARED MAP EDITOR (#1046).
 *
 * `@erichexter/map-editor` (published from airsoft-app, #20) talks to its host only through the
 * MapEditorStorage interface. This is Planning's side of it: each call goes to Planning's
 * /api/plans/{planId}/map routes through the same `api` the vendored editor uses today. No route, verb or
 * body changes, so Planning behaves as it did.
 *
 * Planning's editor does not call this yet. It still renders the vendored copy in src/vendor/map-editor,
 * because the package's editor has no place for three things Planning needs: saved points with an audience,
 * the trace layer panel (#1029), and MapLibre's CSP build. When the package gains them, the page passes
 * `planningMapStorage` as the `storage` prop and the vendored copy goes. mapEditorStorage.test.ts holds this
 * adapter to the interface until then, so a package upgrade that adds a method fails here, not in a browser.
 *
 * `importOsm` stays and refuses plainly (501, `notInPlanning`), exactly as the vendored adapter does.
 */
export const planningMapStorage: MapEditorStorage = {
  loadAoConfig: (id) => api.aoConfig(id),
  saveBoundary: (id, polygon) => api.putBoundary(id, polygon),
  saveGrid: (id, grid) => api.putGrid(id, grid),
  saveBasemap: (id, basemap) => api.putBasemap(id, basemap),

  listRoutes: (id) => api.routes(id),
  createRoute: (id, body) => api.createRoute(id, body),
  updateRoute: (id, routeWireId, patch) => api.updateRoute(id, routeWireId, patch),
  deleteRoute: (id, routeWireId) => api.deleteRoute(id, routeWireId),

  listZones: (id) => api.zones(id),
  createZone: (id, body) => api.createZone(id, body),
  deleteZone: (id, zoneId) => api.deleteZone(id, zoneId),

  listStructures: (id) => api.structures(id),
  createStructure: (id, body) => api.createStructure(id, body),
  updateStructure: (id, sid, patch) => api.updateStructure(id, sid, patch),
  deleteStructure: (id, sid) => api.deleteStructure(id, sid),

  listStreets: (id) => api.streets(id),
  createStreet: (id, body) => api.createStreet(id, body),
  updateStreet: (id, sid, patch) => api.updateStreet(id, sid, patch),
  deleteStreet: (id, sid) => api.deleteStreet(id, sid),

  importOsm: (id, numbering) => api.importOsm(id, numbering),
}
