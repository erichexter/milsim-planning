/*
 * THE STORAGE ADAPTER for the vendored Tracking map editor (#1028).
 *
 * The editor in this folder is Tracking web's, copied from erichexter/airsoft-app at 10db35a. It
 * imported `api` and its types from Tracking's `src/api.ts`; this file takes that module's place, with
 * the same names and shapes, and sends every call to Planning's /api/plans/{planId}/map routes instead
 * of Tracking's /events/{id}. Planning's tables and wire shapes are Tracking's (see MapFeatures.cs), so
 * nothing here translates a field: it only changes where the request goes.
 *
 * When Tracking publishes the editor as a package (#1045, #1046), this adapter is what Planning hands
 * to it, and the copied files go.
 */
import { ApiError, api as planning, del, get, post, put } from '@/lib/api'

export { ApiError }

// ── Tracking's types (airsoft-app apps/web/src/api.ts at 10db35a), the ones the editor reads ─────────

export type GridMode = 'None' | 'Simple' | 'Military'
export interface GeoPolygon { type: 'Polygon'; coordinates: number[][][] }
export type GridLabelPlacement = 'Cell' | 'Corner' | 'Edge'
export type GridLabelSize = 'Small' | 'Medium' | 'Large'
export interface GridConfig { mode: GridMode; cellMeters: number; originLatE7: number | null; originLonE7: number | null; labelPlacement?: GridLabelPlacement; labelSize?: GridLabelSize; lineWidthPx?: number; lineOpacityPct?: number; lineColor?: 'white' | 'black' }
export interface EventBasemap { name: string; tileUrl: string; attribution: string; minZoom: number; maxZoom: number; attestedAt?: string | null }
export interface EventBasemapIn { name: string; tileUrl: string; attribution: string; minZoom: number; maxZoom: number; attested: boolean }
export interface AoConfig { boundary: GeoPolygon | null; grid: GridConfig; basemap?: EventBasemap | null }
export interface RoutePoint { latE7: number; lonE7: number }
export interface Route { wireId: number; label: string; color: number; points: RoutePoint[]; authorWireId: number; createdAt: string }
export type ZoneType = 'OutOfPlay' | 'Staging' | 'Spawn' | 'NoFire' | 'Objective' | 'Custom'
export interface GeoLineString { type: 'LineString'; coordinates: number[][] }
export interface Structure { id: string; number: number; latE7: number; lonE7: number; footprint: GeoPolygon | null; label: string | null; source: 'Osm' | 'Manual'; createdAt: string }
export interface Street { id: string; name: string; geometry: GeoLineString; source: string; createdAt: string }
export interface CreateStructureBody { latE7: number; lonE7: number; footprint?: GeoPolygon | null; number?: number; label?: string | null }
export interface CreateStreetBody { geometry: GeoLineString; name: string }
export interface ImportOsmResult { imported: { structures: number; streets: number }; structures: Structure[]; streets: Street[] }
export interface CreateRouteBody { label: string; color: number; points: RoutePoint[]; authorWireId?: number | null }

// ── Tracking's shapes plus Planning's audience (Planning only) ────────────────────────────────────

/** Who sees a point or zone: the side, a platoon, a squad, or leaders (Planning only, never sent). */
export interface PlanningAudience { scope: 'Faction' | 'Platoon' | 'Squad' | 'Leaders'; unitId?: string | null; unitWireId?: number | null }
export interface Zone { id: string; type: ZoneType; polygon: GeoPolygon; fillColorRgb: number; fillOpacityPct: number; label?: string | null; createdAt: string; audience?: PlanningAudience; leadersOnly?: boolean; sendsToTracking?: boolean }
export interface CreateZoneBody { type: ZoneType; polygon: GeoPolygon; fillColorRgb?: number; fillOpacityPct?: number; label?: string | null; audience?: PlanningAudience }
export interface PlanningPoi { wireId: number; icon: string; color: number; affiliation: string; latE7: number; lonE7: number; radiusM: number; audience: PlanningAudience; objective: boolean; name?: string | null; leadersOnly: boolean; sendsToTracking: boolean; createdAt: string }
export interface CreatePoiBody { icon: string; color: number; latE7: number; lonE7: number; radiusM: number; objective: boolean; name?: string | null; affiliation?: string; audience: PlanningAudience }
export interface UnitChoice { id: string; kind: 'Platoon' | 'Squad'; name: string }

const m = (planId: string, path: string) => `/plans/${planId}/map/${path}`

/** The same method names the editor calls on Tracking's `api`. `id` is the plan's id. */
export const api = {
  aoConfig: (id: string) => get<AoConfig>(m(id, 'ao-config')),
  putBoundary: (id: string, polygon: GeoPolygon | null) => put<AoConfig>(m(id, 'boundary'), polygon),
  putGrid: (id: string, grid: GridConfig) => put<AoConfig>(m(id, 'grid'), grid),
  putBasemap: (id: string, basemap: EventBasemapIn | null) => put<AoConfig>(m(id, 'basemap'), basemap),

  routes: (id: string) => get<{ routes: Route[] }>(m(id, 'routes')),
  createRoute: (id: string, body: CreateRouteBody) => post<Route>(m(id, 'routes'), body),
  updateRoute: (id: string, routeWireId: number, patch: { label?: string; color?: number }) => put<Route>(m(id, `routes/${routeWireId}`), patch),
  deleteRoute: (id: string, routeWireId: number) => del<void>(m(id, `routes/${routeWireId}`)),

  zones: (id: string) => get<{ zones: Zone[] }>(m(id, 'zones')),
  createZone: (id: string, body: CreateZoneBody) => post<Zone>(m(id, 'zones'), body),
  deleteZone: (id: string, zoneId: string) => del<void>(m(id, `zones/${zoneId}`)),

  structures: (id: string) => get<{ structures: Structure[] }>(m(id, 'structures')),
  createStructure: (id: string, body: CreateStructureBody) => post<Structure>(m(id, 'structures'), body),
  updateStructure: (id: string, sid: string, patch: { number?: number; label?: string | null }) =>
    planning<Structure>(m(id, `structures/${sid}`), { method: 'PATCH', body: JSON.stringify(patch) }),
  deleteStructure: (id: string, sid: string) => del<void>(m(id, `structures/${sid}`)),
  streets: (id: string) => get<{ streets: Street[] }>(m(id, 'streets')),
  createStreet: (id: string, body: CreateStreetBody) => post<Street>(m(id, 'streets'), body),
  updateStreet: (id: string, sid: string, patch: { name: string }) =>
    planning<Street>(m(id, `streets/${sid}`), { method: 'PATCH', body: JSON.stringify(patch) }),
  deleteStreet: (id: string, sid: string) => del<void>(m(id, `streets/${sid}`)),

  /* Tracking imports buildings and roads from OpenStreetMap on its server. Planning has no such
   * route yet, so this refuses plainly instead of failing as a network error. */
  importOsm: async (_id: string, _numbering?: 'sequential' | 'streetBlock'): Promise<ImportOsmResult> => {
    void _id
    void _numbering
    throw new ApiError(501, 'notInPlanning', 'Importing buildings and roads from OpenStreetMap is not available in Planning yet. Add them by hand.')
  },

  // ── Planning only: saved points with an audience (Tracking's editor keeps points as a draft) ──
  pois: (id: string) => get<{ pois: PlanningPoi[] }>(m(id, 'pois')),
  createPoi: (id: string, body: CreatePoiBody) => post<PlanningPoi>(m(id, 'pois'), body),
  updatePoi: (id: string, wireId: number, patch: { name?: string | null; audience?: PlanningAudience }) =>
    planning<PlanningPoi>(m(id, `pois/${wireId}`), { method: 'PATCH', body: JSON.stringify(patch) }),
  deletePoi: (id: string, wireId: number) => del<void>(m(id, `pois/${wireId}`)),

  /** The side's platoons and squads, for "Who sees it". */
  units: async (id: string): Promise<UnitChoice[]> => {
    const tree = await get<{ platoons: { id: string; name: string; squads: { id: string; name: string }[] }[] }>(`/plans/${id}/units`)
    return tree.platoons.flatMap((p) => [
      { id: p.id, kind: 'Platoon' as const, name: p.name },
      ...p.squads.map((s) => ({ id: s.id, kind: 'Squad' as const, name: s.name })),
    ])
  },
}
