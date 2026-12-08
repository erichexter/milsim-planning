import { describe, expect, it, vi, beforeEach } from 'vitest'
import { act, cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'
import { mapDraftKey } from '@/lib/mapDraft'

/*
 * MP2 "nothing lost" (#1083, M2 review M2): a half-drawn shape survives Done, the side menu, a failed
 * save and a reload, because the editor keeps it on the device and reads it back when it mounts.
 *
 * This renders the REAL vendored editor. Only MapLibre is a fake, because the test DOM has no WebGL.
 * The fake map keeps its click handler, so a test can click the map the way a leader does.
 */
const fake = vi.hoisted(() => ({ maps: [] as { click: (lng: number, lat: number) => void }[] }))

vi.mock('@/vendor/map-editor/maplibre', () => {
  class FakeMap {
    handlers: Record<string, ((e: unknown) => void)[]> = {}
    constructor() {
      fake.maps.push(this)
      // Any MapLibre call the editor makes that this fake does not model is a no-op.
      return new Proxy(this, {
        get: (t, p) => (p in t ? (t as Record<string | symbol, unknown>)[p] : () => undefined),
      })
    }
    on(e: string, cb: (e: unknown) => void) { (this.handlers[e] ??= []).push(cb); return this }
    isStyleLoaded() { return false }
    getCenter() { return { lng: 0, lat: 0 } }
    click(lng: number, lat: number) { for (const cb of this.handlers.click ?? []) cb({ lngLat: { lng, lat } }) }
  }
  class Stub { constructor() { return new Proxy(this, { get: (t, p) => (p in t ? (t as Record<string | symbol, unknown>)[p] : () => undefined) }) } }
  return { default: { Map: FakeMap, NavigationControl: Stub, Marker: Stub, LngLatBounds: Stub, Popup: Stub } }
})
// The trace layer panel is Planning's own and has its own tests.
vi.mock('@/components/TracePanel', () => ({ default: () => null }))

const KEY = mapDraftKey('p1')
let routeSave: () => Response

beforeEach(() => {
  vi.restoreAllMocks()
  cleanup()
  fake.maps.length = 0
  localStorage.removeItem(KEY)
  routeSave = () => json({}, 201)
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    const method = (init?.method ?? 'GET').toUpperCase()
    if (url === '/plan/api/account') return json(ACCOUNT)
    if (method === 'POST' && url === '/plan/api/plans/p1/map/routes') return routeSave()
    if (method === 'GET' && url === '/plan/api/plans/p1/map/routes') return json({ routes: [] })
    // Everything else the editor and the map page load: nothing saved yet.
    return new Response(null, { status: 404 })
  })
})

const lastMap = () => fake.maps[fake.maps.length - 1]
// The editor is lazy-loaded and large; the first import in a busy full run takes more than findBy's 1 s.
const LOAD = { timeout: 10_000 }

async function drawTwoRoutePoints() {
  const r = renderAt('/plans/p1/map/edit')
  await userEvent.click(await screen.findByRole('button', { name: 'Draw route' }, LOAD))
  act(() => { lastMap().click(-97.1, 31.1); lastMap().click(-97.2, 31.2) })
  expect(await screen.findByText('Click waypoints (2). Finish to save (needs 2+).')).toBeInTheDocument()
  return r
}

const stored = () => JSON.parse(localStorage.getItem(KEY) ?? 'null') as { kind: string; verts: number[][] } | null

async function expectRestored() {
  expect(await screen.findByText('Click waypoints (2). Finish to save (needs 2+).', {}, LOAD)).toBeInTheDocument()
  expect(screen.getByText('Your unfinished route is back. Finish it or cancel it.')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'Finish' })).toBeEnabled()
}

describe('MP2: a half-drawn shape is not lost (M2 review M2)', () => {
  it('keeps the shape on the device as it is drawn', async () => {
    await drawTwoRoutePoints()
    expect(stored()).toEqual({ kind: 'route', verts: [[-97.1, 31.1], [-97.2, 31.2]], label: 'Axis Red', color: '#ff4d4d' })
  })

  it('Done: leave with Done, come back, and the route is still there', async () => {
    const { router } = await drawTwoRoutePoints()
    await userEvent.click(screen.getByRole('link', { name: 'Done' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/plans/p1/map'))
    expect(screen.queryByText(/Click waypoints/)).not.toBeInTheDocument()
    await act(() => router.navigate('/plans/p1/map/edit'))
    await expectRestored()
  })

  it('side menu: leave by the side menu, come back, and the route is still there', async () => {
    const { router } = await drawTwoRoutePoints()
    await userEvent.click(screen.getAllByRole('link', { name: 'Overview' })[0])
    await waitFor(() => expect(router.state.location.pathname).toBe('/plans/p1'))
    await act(() => router.navigate('/plans/p1/map/edit'))
    await expectRestored()
  })

  it('reload: a new page load gets the route back from the device', async () => {
    const first = await drawTwoRoutePoints()
    first.unmount()
    renderAt('/plans/p1/map/edit')
    await expectRestored()
  })

  it('failed save: the route stays on the map and on the device, and a later save clears it', async () => {
    routeSave = () => json({ title: 'Server error' }, 500)
    await drawTwoRoutePoints()
    await userEvent.click(screen.getByRole('button', { name: 'Finish' }))
    expect(await screen.findByText(/Route save failed: .*Your route is still here: try Finish again\./)).toBeInTheDocument()
    expect(screen.getByText('Click waypoints (2). Finish to save (needs 2+).')).toBeInTheDocument()
    expect(stored()?.verts).toHaveLength(2)

    // Control: the save works now, so the draft goes from the device.
    routeSave = () => json({}, 201)
    await userEvent.click(screen.getByRole('button', { name: 'Finish' }))
    expect(await screen.findByText('Route saved.')).toBeInTheDocument()
    expect(localStorage.getItem(KEY)).toBeNull()
  })

  it('control: Cancel drops the draft, and a fresh editor starts clean', async () => {
    const first = await drawTwoRoutePoints()
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(localStorage.getItem(KEY)).toBeNull()
    first.unmount()
    renderAt('/plans/p1/map/edit')
    expect(await screen.findByRole('button', { name: 'Draw route' }, LOAD)).toBeInTheDocument()
    expect(screen.queryByText(/unfinished/)).not.toBeInTheDocument()
  })

  it('ignores a bad value on the device instead of breaking the editor', async () => {
    localStorage.setItem(KEY, '{"kind":"route","verts":[["x",1]]}')
    renderAt('/plans/p1/map/edit')
    expect(await screen.findByRole('button', { name: 'Draw route' }, LOAD)).toBeInTheDocument()
    expect(screen.queryByText(/unfinished/)).not.toBeInTheDocument()
  })
})
