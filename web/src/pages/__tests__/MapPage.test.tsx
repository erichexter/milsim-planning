import { describe, expect, it, vi, beforeEach } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { MapSummary } from '@/lib/mapPack'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const API = '/plan/api/plans/p1'
// The README's sample AO: about 30 tiles, about 1.5 MB.
const SUMMARY: MapSummary = {
  hasAo: true,
  areaKm2: 2.39,
  baseLayer: 'Satellite',
  minZoom: 13,
  maxZoom: 16,
  minZoomAllowed: 13,
  maxZoomAllowed: 16,
  pack: { tiles: 30, bytes: 1_536_000, warn: false, topZoomDropped: false, effectiveMaxZoom: 16 },
  tileTest: { passed: true, at: '2026-12-05T18:00:00Z', minZoom: 13, maxZoom: 16, error: null },
  gridMode: 'Military',
  points: 9,
  zones: 2,
  leadersOnly: 1,
  routes: 0,
}
const BOUNDARY = { type: 'Polygon', coordinates: [[[-97.8, 30.25], [-97.784, 30.25], [-97.784, 30.264], [-97.8, 30.264], [-97.8, 30.25]]] }
const RESOURCES = [
  { id: 'r1', externalUrl: null, instructions: null, friendlyName: 'Kestrel field map (print).pdf', contentType: 'application/pdf', order: 0, isFile: true, sizeBytes: 4_200_000, leadersOnly: false },
  { id: 'r2', externalUrl: 'https://caltopo.com/m/ABC1', instructions: null, friendlyName: 'CalTopo team map', contentType: null, order: 1, isFile: false, sizeBytes: null, leadersOnly: true },
]

function stub(extra: Record<string, (init?: RequestInit) => Response> = {}, summary: MapSummary = SUMMARY) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [`GET ${API}/map/summary`]: () => json(summary),
      [`GET ${API}/map/ao-config`]: () => json({ boundary: summary.hasAo ? BOUNDARY : null, grid: null, basemap: null }),
      [`GET ${API}/map-resources`]: () => json(RESOURCES),
      ...extra,
    }),
  )
}

const row = (title: string) => screen.getByTestId(`row-${title}`)

describe('MP1: the map page (#1027)', () => {
  it('shows X02 "No AO yet" until the AO is drawn', async () => {
    stub({}, { ...SUMMARY, hasAo: false, pack: null, tileTest: null, points: 0, zones: 0, leadersOnly: 0 })
    renderAt('/plans/p1/map')
    const card = await screen.findByTestId('no-ao')
    expect(within(card).getByRole('heading', { name: 'No AO yet' })).toBeInTheDocument()
    expect(card).toHaveTextContent('Draw the play area first. Tracking needs it, and it sets the offline map for players.')
    expect(within(card).getByRole('link', { name: 'Draw the AO' })).toHaveAttribute('href', '/plans/p1/map/edit')
    expect(screen.queryByTestId('side-map')).not.toBeInTheDocument()
  })

  it('shows the board rows: AO, base layer test, pack size, points and zones, grid', async () => {
    stub()
    renderAt('/plans/p1/map')
    await screen.findByTestId('side-map')
    expect(screen.getByRole('heading', { name: "Raven's map" })).toBeInTheDocument()
    expect(screen.getByText("Goes to Raven's game")).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open map editor' })).toHaveAttribute('href', '/plans/p1/map/edit')
    expect(row('AO boundary')).toHaveTextContent('Drawn · 2.4 km²')
    expect(row('Base layer')).toHaveTextContent('Satellite · test passed (13, 16)')
    expect(row('Zoom range')).toHaveTextContent('13 – 16 · ≈ 30 tiles, about 1.5 MB per phone')
    expect(row('Points and zones')).toHaveTextContent('9 points, 2 zones · 1 leaders-only item stays in Planning')
    expect(row('Grid')).toHaveTextContent('Military grid (MGRS-style)')
    // The preview: Satellite tiles from the one allowed host, and the AO over them.
    await waitFor(() => expect(screen.getByTestId('ao-preview').querySelector('polygon')).not.toBeNull())
    const hrefs = [...screen.getByTestId('ao-preview').querySelectorAll('image')].map((i) => i.getAttribute('href'))
    expect(hrefs.length).toBeGreaterThan(0)
    expect(hrefs.every((h) => h?.startsWith('https://tiles.hexception.com/usgs/imagery/'))).toBe(true)
  })

  it('shows a failed tile test and runs it again on request', async () => {
    const failed = { ...SUMMARY, tileTest: { ...SUMMARY.tileTest!, passed: false, error: 'Zoom 16 failed: the tile server answered 404.' } }
    const test = vi.fn(() => json(SUMMARY))
    stub({ [`POST ${API}/map/tile-test`]: test }, failed)
    renderAt('/plans/p1/map')
    await screen.findByTestId('side-map')
    expect(row('Base layer')).toHaveTextContent('Satellite · test failed. Zoom 16 failed: the tile server answered 404.')
    fireEvent.click(screen.getByRole('button', { name: 'Test again' }))
    await waitFor(() => expect(row('Base layer')).toHaveTextContent('Satellite · test passed (13, 16)'))
    expect(test).toHaveBeenCalledTimes(1)
  })

  it('saves the highest zoom from the slider, which runs the tile test', async () => {
    const save = vi.fn((init?: RequestInit) => {
      expect(JSON.parse(String(init?.body))).toEqual({ minZoom: 13, maxZoom: 15 })
      return json({ ...SUMMARY, maxZoom: 15, pack: { ...SUMMARY.pack!, tiles: 14, bytes: 716_800 }, tileTest: { ...SUMMARY.tileTest!, maxZoom: 15 } })
    })
    stub({ [`PUT ${API}/map/pack-range`]: save })
    renderAt('/plans/p1/map')
    await screen.findByTestId('side-map')
    const slider = screen.getByLabelText('Highest zoom')
    expect(slider).toHaveAttribute('min', '13')
    expect(slider).toHaveAttribute('max', '16')
    fireEvent.change(slider, { target: { value: '15' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save and test' }))
    await waitFor(() => expect(row('Zoom range')).toHaveTextContent('13 – 15 · ≈ 14 tiles, about 717 KB per phone'))
    expect(row('Base layer')).toHaveTextContent('test passed (13, 15)')
    expect(save).toHaveBeenCalledTimes(1)
  })

  it('warns above 12,000 tiles and says when Tracking drops the top zoom', async () => {
    stub({}, { ...SUMMARY, pack: { tiles: 39_000, bytes: 39_000 * 51_200, warn: true, topZoomDropped: true, effectiveMaxZoom: 15 } })
    renderAt('/plans/p1/map')
    expect(await screen.findByText(/over 40,000 tiles, so Tracking stops at zoom 15/)).toBeInTheDocument()
  })

  it('lists files and links, adds a link, and removes one', async () => {
    const add = vi.fn((init?: RequestInit) => {
      expect(JSON.parse(String(init?.body))).toEqual({ externalUrl: 'https://example.com/map', friendlyName: 'Team map', leadersOnly: true })
      return json({ id: 'r3' }, 201)
    })
    const remove = vi.fn(() => new Response(null, { status: 204 }))
    stub({ [`POST ${API}/map-resources/external`]: add, [`DELETE ${API}/map-resources/r2`]: remove })
    renderAt('/plans/p1/map')
    const files = await screen.findByTestId('map-files')
    expect(within(files).getByRole('heading', { name: 'Files and links for Raven' })).toBeInTheDocument()
    expect(await within(files).findByText('PDF · 4.2 MB')).toBeInTheDocument()
    expect(within(files).getByText('Link · caltopo.com')).toBeInTheDocument()
    // M7 (#1248): the leader is told who sees each file, and which ones are leaders only.
    expect(within(files).getByTestId('files-audience')).toHaveTextContent(
      'Every player on Raven can see and open each file and link here, unless you mark it leaders only. Leaders only means squad leaders and up.',
    )
    expect(within(files).getAllByText('Leaders only')).toHaveLength(1)
    expect(within(files).getByText('PDF, PNG, JPG, KMZ · up to 10 MB')).toBeInTheDocument()

    fireEvent.click(within(files).getByRole('button', { name: 'Add link' }))
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Team map' } })
    fireEvent.change(screen.getByLabelText(/Web address/), { target: { value: 'https://example.com/map' } })
    fireEvent.click(screen.getByLabelText('Leaders only (squad leaders and up)'))
    fireEvent.click(screen.getByRole('button', { name: 'Save link' }))
    await waitFor(() => expect(add).toHaveBeenCalledTimes(1))

    fireEvent.click(within(files).getAllByRole('button', { name: 'Remove' })[1])
    await waitFor(() => expect(remove).toHaveBeenCalledTimes(1))
  })

  it('marks a file leaders only, and a link back to everyone (#1248)', async () => {
    const bodies: Record<string, unknown> = {}
    const audience = (id: string) => (init?: RequestInit) => {
      bodies[id] = JSON.parse(String(init?.body))
      return json({})
    }
    stub({ [`PUT ${API}/map-resources/r1/audience`]: audience('r1'), [`PUT ${API}/map-resources/r2/audience`]: audience('r2') })
    renderAt('/plans/p1/map')
    const files = await screen.findByTestId('map-files')
    fireEvent.click(await within(files).findByRole('button', { name: 'Make leaders only' }))
    fireEvent.click(within(files).getByRole('button', { name: 'Show to everyone' }))
    await waitFor(() => expect(bodies).toEqual({ r1: { leadersOnly: true }, r2: { leadersOnly: false } }))
  })

  it('uploads a dropped KMZ through the slot, the file PUT, and confirm', async () => {
    const calls: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
      const method = (init?.method ?? 'GET').toUpperCase()
      if (method === 'GET') {
        if (url.endsWith('/fields')) return json([]) // the account menu's own read
        if (url.endsWith('/account')) return json(ACCOUNT)
        if (url.endsWith('/map/summary')) return json(SUMMARY)
        if (url.endsWith('/map/ao-config')) return json({ boundary: BOUNDARY })
        if (url.endsWith('/map-resources')) return json([])
      }
      calls.push(`${method} ${url.replace(/[0-9a-f-]{36}/g, 'ID')} ${(init?.headers as Record<string, string>)?.['Content-Type'] ?? ''}`)
      if (url.endsWith('/upload-url')) return json({ presignedPutUrl: '/plan/api/plans/p1/files/ID/U/overlay.kmz', r2Key: 'plans/k' })
      if (url.includes('/files/')) return json({ size: 4 })
      return new Response(null, { status: 204 })
    })
    renderAt('/plans/p1/map')
    const zone = await screen.findByTestId('dropzone')
    const file = new File(['PK..'], 'overlay.kmz', { type: '' })
    fireEvent.drop(zone, { dataTransfer: { files: [file] } })
    await waitFor(() => expect(calls).toHaveLength(3))
    expect(calls).toEqual([
      'POST /plan/api/plans/p1/map-resources/ID/upload-url application/json',
      'PUT /plan/api/plans/p1/files/ID/U/overlay.kmz application/vnd.google-earth.kmz',
      'POST /plan/api/plans/p1/map-resources/ID/confirm application/json',
    ])
  })

  it('is for staff: a unit leader gets the E03 card', async () => {
    stub()
    renderAt('/plans/p1/map', { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    expect(await screen.findByTestId('no-access-heading')).toBeInTheDocument()
    expect(screen.queryByTestId('map-page')).not.toBeInTheDocument()
  })
})
