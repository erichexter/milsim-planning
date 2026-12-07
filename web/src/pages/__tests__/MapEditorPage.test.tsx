import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

// MapLibre needs WebGL, which the test DOM does not have; the editor itself is Tracking's and is
// exercised by the Playwright draw test against the real stack.
vi.mock('@/vendor/map-editor/Editor', () => ({ default: () => <div data-testid="vendored-editor" /> }))

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('MP2: the map editor page (#1028)', () => {
  it('frames the vendored editor with the plan, Done, and the event-map note', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        // The trace layer panel (#1029) asks whether the side has one.
        'GET /plan/api/plans/p1/map/trace': () => new Response(null, { status: 204 }),
      }),
    )
    renderAt('/plans/p1/map/edit')
    expect(await screen.findByTestId('vendored-editor')).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'Map · Task Force Raven · OP: KESTREL RIDGE' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Done' })).toHaveAttribute('href', '/plans/p1/map')
    expect(screen.getByTestId('event-map-note')).toHaveTextContent('Planning does not show it here; Tracking does.')
  })

  it('is for staff: a unit leader gets the E03 card, not the editor', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT) }))
    renderAt('/plans/p1/map/edit', { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    expect(await screen.findByTestId('no-access-heading')).toBeInTheDocument()
    expect(screen.queryByTestId('map-editor')).not.toBeInTheDocument()
    expect(screen.queryByTestId('vendored-editor')).not.toBeInTheDocument()
  })
})
