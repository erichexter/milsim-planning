import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MapEditorStorage } from '@erichexter/map-editor'
import { planningMapStorage } from '@/lib/mapEditorStorage'
import { saveTokens } from '@/lib/session'

/* Planning's storage for the shared map editor package (#1046) must implement every method of the
 * package's MapEditorStorage interface, and each call must reach Planning's route for it.
 *
 * METHODS is typed `Record<keyof MapEditorStorage, true>`: when a package upgrade adds a method, tsc
 * fails on this file until the adapter and this list both gain it. Without the typed record, a method
 * list that is read from the adapter itself would pass for whatever the adapter happens to hold. */

const METHODS: Record<keyof MapEditorStorage, true> = {
  loadAoConfig: true, saveBoundary: true, saveGrid: true, saveBasemap: true,
  listRoutes: true, createRoute: true, updateRoute: true, deleteRoute: true,
  listZones: true, createZone: true, deleteZone: true,
  listStructures: true, createStructure: true, updateStructure: true, deleteStructure: true,
  listStreets: true, createStreet: true, updateStreet: true, deleteStreet: true,
  importOsm: true,
  listPois: true, createPoi: true, updatePoi: true, deletePoi: true, listUnits: true,
}

describe('planningMapStorage', () => {
  const calls: string[] = []
  beforeEach(() => {
    calls.length = 0
    vi.restoreAllMocks()
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      calls.push(`${(init?.method ?? 'GET').toUpperCase()} ${String(input)}`)
      return new Response('{"platoons":[]}', { status: 200, headers: { 'Content-Type': 'application/json' } })
    })
  })

  it('has every method of the package interface', () => {
    const names = Object.keys(METHODS)
    expect(names.length).toBeGreaterThanOrEqual(25) // an empty list would pass the loop below
    for (const n of names) expect(typeof (planningMapStorage as unknown as Record<string, unknown>)[n], n).toBe('function')
  })

  it("sends each call to Planning's map route for it", async () => {
    const s = planningMapStorage
    const poly = { type: 'Polygon' as const, coordinates: [[[0, 0], [1, 0], [1, 1], [0, 0]]] }
    const line = { type: 'LineString' as const, coordinates: [[0, 0], [1, 1]] }
    await s.loadAoConfig('p1')
    await s.saveBoundary('p1', poly)
    await s.saveGrid('p1', { mode: 'Military', cellMeters: 100, originLatE7: null, originLonE7: null })
    await s.saveBasemap('p1', null)
    await s.listRoutes('p1')
    await s.createRoute('p1', { label: 'A', color: 1, points: [] })
    await s.updateRoute('p1', 3, { label: 'x' })
    await s.deleteRoute('p1', 3)
    await s.listZones('p1')
    await s.createZone('p1', { type: 'Spawn', polygon: poly })
    await s.deleteZone('p1', 'z1')
    await s.listStructures('p1')
    await s.createStructure('p1', { latE7: 1, lonE7: 2 })
    await s.updateStructure('p1', 's1', { label: 'Barn' })
    await s.deleteStructure('p1', 's1')
    await s.listStreets('p1')
    await s.createStreet('p1', { name: 'Rd', geometry: line })
    await s.updateStreet('p1', 'r1', { name: 'Main' })
    await s.deleteStreet('p1', 'r1')
    await s.listPois!('p1')
    await s.createPoi!('p1', { name: 'CP', audience: { kind: 'All' } } as never)
    await s.updatePoi!('p1', 4, { name: 'CP2' })
    await s.deletePoi!('p1', 4)
    await s.listUnits!('p1')
    const base = '/plan/api/plans/p1/map'
    expect(calls).toEqual([
      `GET ${base}/ao-config`,
      `PUT ${base}/boundary`,
      `PUT ${base}/grid`,
      `PUT ${base}/basemap`,
      `GET ${base}/routes`,
      `POST ${base}/routes`,
      `PUT ${base}/routes/3`,
      `DELETE ${base}/routes/3`,
      `GET ${base}/zones`,
      `POST ${base}/zones`,
      `DELETE ${base}/zones/z1`,
      `GET ${base}/structures`,
      `POST ${base}/structures`,
      `PATCH ${base}/structures/s1`,
      `DELETE ${base}/structures/s1`,
      `GET ${base}/streets`,
      `POST ${base}/streets`,
      `PATCH ${base}/streets/r1`,
      `DELETE ${base}/streets/r1`,
      `GET ${base}/pois`,
      `POST ${base}/pois`,
      `PATCH ${base}/pois/4`,
      `DELETE ${base}/pois/4`,
      'GET /plan/api/plans/p1/units',
    ])
    // 24 calls above plus importOsm, which is checked next: it must be every method but one.
    expect(calls.length).toBe(Object.keys(METHODS).length - 1)
  })

  it('refuses the OpenStreetMap import plainly, with no request', async () => {
    await expect(planningMapStorage.importOsm!('p1')).rejects.toMatchObject({ status: 501, reason: 'notInPlanning' })
    expect(calls).toEqual([])
  })
})
