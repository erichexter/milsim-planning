import { describe, expect, it, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClientProvider } from '@tanstack/react-query'
import { json, routeFetch } from '@/test/render'
import { makeQueryClient } from '@/routes'
import { saveTokens } from '@/lib/session'
import { planningTransformRequest, type TraceLayer } from '@/lib/trace'
import TracePanel from '@/components/TracePanel'

// The panel draws on a MapLibre map only when it has one; these tests give it none (no WebGL here).
vi.mock('@/vendor/map-editor/maplibre', () => ({ default: { Marker: class {} } }))

const LAYER: TraceLayer = {
  id: 't1', fileName: 'kestrel-field-map.pdf', contentType: 'application/pdf', status: 'needsPins', error: null,
  imageWidth: 4096, imageHeight: 2731, pins: [], opacityPct: 50, minZoom: 0, maxZoom: 0, corners: null, version: 1,
  planningOnly: true, sendsToTracking: false,
}

function show(layer: TraceLayer | null, extra: Record<string, (init?: RequestInit) => Response> = {}) {
  const fetchSpy = vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/plans/p1/map/trace': () => (layer ? json(layer) : new Response(null, { status: 204 })),
      ...extra,
    }),
  )
  render(
    <QueryClientProvider client={makeQueryClient()}>
      <TracePanel planId="p1" map={null} />
    </QueryClientProvider>,
  )
  return fetchSpy
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('MP2: the trace layer panel (#1029)', () => {
  it('says Planning only and Not sent, and offers the upload', async () => {
    show(null)
    expect(await screen.findByRole('button', { name: 'Upload field map' })).toBeInTheDocument()
    expect(screen.getByText('Trace layer · Planning only')).toBeInTheDocument()
    expect(screen.getByText('Not sent')).toBeInTheDocument()
    // The board's "PLANNING WORK: PDF TO TILES" is a note for the builders, not for a leader.
    expect(screen.getByTestId('trace-panel')).not.toHaveTextContent(/planning work/i)
  })

  it('uploads the file as multipart and shows it converting', async () => {
    const spy = show(null, {
      'POST /plan/api/plans/p1/map/trace': () => json({ ...LAYER, status: 'converting' }, 202),
    })
    await screen.findByRole('button', { name: 'Upload field map' })
    await userEvent.upload(screen.getByTestId('trace-file'), new File(['%PDF-1.4'], 'kestrel-field-map.pdf', { type: 'application/pdf' }))
    expect(await screen.findByTestId('trace-status')).toHaveTextContent('Converting kestrel-field-map.pdf…')
    const call = spy.mock.calls.find(([, init]) => init?.method === 'POST')!
    expect(call[1]!.body).toBeInstanceOf(FormData)
    expect((call[1]!.body as FormData).get('file')).toBeInstanceOf(File)
  })

  it('counts the pins as the board does, and offers to place them', async () => {
    show(LAYER)
    expect(await screen.findByTestId('trace-status')).toHaveTextContent('kestrel-field-map.pdf · 0 of 3 pins placed')
    expect(screen.getByRole('button', { name: 'Place pins' })).toBeInTheDocument()
  })

  it('shows the opacity when the layer is on the map', async () => {
    show({ ...LAYER, status: 'ready', opacityPct: 50, pins: [{ x: 0, y: 0, latE7: 1, lonE7: 1 }, { x: 1, y: 0, latE7: 1, lonE7: 2 }, { x: 0, y: 1, latE7: 2, lonE7: 1 }], corners: [[0, 0], [1, 0], [1, 1], [0, 1]] })
    expect(await screen.findByTestId('trace-status')).toHaveTextContent('3 of 3 pins placed')
    expect(screen.getByRole('slider', { name: 'Trace layer opacity' })).toHaveValue('50')
    expect(screen.getByText('50%')).toBeInTheDocument()
  })

  it('shows why a file could not be used', async () => {
    show({ ...LAYER, status: 'failed', error: 'The picture is too large. Use one under 30 megapixels.' })
    expect(await screen.findByRole('alert')).toHaveTextContent('The picture is too large.')
    expect(screen.getByRole('button', { name: 'Replace file' })).toBeInTheDocument()
  })
})

describe('the tile requests', () => {
  it('carry the session to Planning only, never to another host', () => {
    const own = `${window.location.origin}/plan/api/plans/p1/map/trace/tiles/16/1/2.png?v=1`
    expect(planningTransformRequest(own)).toEqual({ url: own, headers: { Authorization: 'Bearer tok' } })
    expect(planningTransformRequest('https://tiles.hexception.com/usgs/imagery/16/2/1')).toBeUndefined()
    expect(planningTransformRequest(`${window.location.origin}/airsoft-api/me`)).toBeUndefined()
  })
})
