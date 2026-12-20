import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '@/vendor/map-editor/api'
import { saveTokens } from '@/lib/session'

/* The vendored Tracking map editor (#1028) talks to Planning only through api.ts. These tests hold
 * two promises: every call the editor makes exists on the adapter, and each one reaches Planning's
 * route for it. The list of calls is read from the editor's own source, so a call added in the next
 * copy from Tracking fails here instead of failing in a leader's browser. */

const DIR = join(__dirname, '../../vendor/map-editor')
const read = (f: string) => readFileSync(join(DIR, f), 'utf8')

describe('the vendored map editor', () => {
  it('finds every api call the editor makes on the adapter', () => {
    const used = new Set<string>()
    for (const f of ['Editor.tsx', 'BaseLayerPanel.tsx'])
      for (const m of read(f).matchAll(/\bapi\.([a-zA-Z]+)\(/g)) used.add(m[1])
    expect(used.size).toBeGreaterThan(15) // a list that came back empty would pass everything below
    for (const name of used) expect(typeof (api as Record<string, unknown>)[name], name).toBe('function')
  })

  it('loads MapLibre only through the CSP build, never the blob-worker one', () => {
    const files = readdirSync(DIR).filter((f) => /\.(ts|tsx)$/.test(f) && f !== 'maplibre.ts' && !f.endsWith('.d.ts'))
    expect(files.length).toBeGreaterThanOrEqual(5) // ao, api, BaseLayerPanel, basemaps, Editor
    for (const f of files) {
      const imports = [...read(f).matchAll(/import\s+(type\s+)?[^;]*?from\s+'maplibre-gl([^']*)'/g)]
      for (const i of imports) {
        // A type-only import or the stylesheet loads no code.
        expect(i[1] === 'type ' || i[2] === '/dist/maplibre-gl.css', `${f}: ${i[0]}`).toBe(true)
      }
    }
    expect(read('maplibre.ts')).toContain("from 'maplibre-gl/dist/maplibre-gl-csp'")
  })

  it("never loads the package's editor or its standard MapLibre build (#1046)", () => {
    // The package's root export pulls in the editor, which imports the standard MapLibre build. Its worker
    // starts from a blob: URL, which Planning's CSP refuses. A type import or a subpath of a pure helper
    // (map/usng, objectiveState, ...) loads no MapLibre, so those are fine.
    const SRC = join(__dirname, '../..')
    const files = (readdirSync(SRC, { recursive: true }) as string[]).filter((f) => /\.(ts|tsx)$/.test(f))
    expect(files.length).toBeGreaterThan(100) // a listing that came back short would pass everything below
    const bad: string[] = []
    let typeOnly = 0
    for (const f of files) {
      const text = readFileSync(join(SRC, f), 'utf8')
      // Planning writes no semicolons, so find each statement by walking back from its `from` clause.
      for (const m of text.matchAll(/from\s+'@erichexter\/map-editor'/g)) {
        const head = text.slice(0, m.index)
        const start = Math.max(head.lastIndexOf('\nimport '), head.lastIndexOf('\nexport '))
        const statement = text.slice(start + 1, m.index! + m[0].length)
        if (/^(import|export)\s+type\s/.test(statement)) typeOnly++
        else bad.push(`${f}: ${statement.replace(/\s+/g, ' ')}`)
      }
    }
    expect(typeOnly, 'the adapter imports the interface as a type').toBeGreaterThan(0)
    expect(bad).toEqual([])
  })

  it('names its source and marks every Planning change', () => {
    for (const f of ['Editor.tsx', 'BaseLayerPanel.tsx', 'ao.ts', 'basemaps.ts'])
      expect(read(f).startsWith('/* VENDORED from erichexter/airsoft-app@10db35a'), f).toBe(true)
    expect(read('Editor.tsx').match(/PLANNING CHANGE/g)?.length ?? 0).toBeGreaterThan(8)
  })
})

describe('the storage adapter', () => {
  const calls: string[] = []
  beforeEach(() => {
    calls.length = 0
    vi.restoreAllMocks()
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      calls.push(`${(init?.method ?? 'GET').toUpperCase()} ${String(input)}`)
      return new Response('{}', { status: 200, headers: { 'Content-Type': 'application/json' } })
    })
  })

  it("sends each of Tracking's calls to Planning's map route for it", async () => {
    const poly = { type: 'Polygon' as const, coordinates: [[[0, 0], [1, 0], [1, 1], [0, 0]]] }
    await api.aoConfig('p1')
    await api.putBoundary('p1', poly)
    await api.putGrid('p1', { mode: 'Military', cellMeters: 100, originLatE7: null, originLonE7: null })
    await api.putBasemap('p1', null)
    await api.routes('p1')
    await api.updateRoute('p1', 3, { label: 'x' })
    await api.deleteRoute('p1', 3)
    await api.createZone('p1', { type: 'Spawn', polygon: poly })
    await api.deleteZone('p1', 'z1')
    await api.updateStructure('p1', 's1', { label: 'Barn' })
    await api.createStreet('p1', { name: 'Rd', geometry: { type: 'LineString', coordinates: [[0, 0], [1, 1]] } })
    await api.deletePoi('p1', 7)
    expect(calls).toEqual([
      'GET /plan/api/plans/p1/map/ao-config',
      'PUT /plan/api/plans/p1/map/boundary',
      'PUT /plan/api/plans/p1/map/grid',
      'PUT /plan/api/plans/p1/map/basemap',
      'GET /plan/api/plans/p1/map/routes',
      'PUT /plan/api/plans/p1/map/routes/3',
      'DELETE /plan/api/plans/p1/map/routes/3',
      'POST /plan/api/plans/p1/map/zones',
      'DELETE /plan/api/plans/p1/map/zones/z1',
      'PATCH /plan/api/plans/p1/map/structures/s1',
      'POST /plan/api/plans/p1/map/streets',
      'DELETE /plan/api/plans/p1/map/pois/7',
    ])
  })

  it('refuses the OpenStreetMap import plainly, with no request', async () => {
    await expect(api.importOsm('p1')).rejects.toMatchObject({ status: 501, reason: 'notInPlanning' })
    expect(calls).toEqual([])
  })
})
