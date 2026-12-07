import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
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
        'GET /plan/api/plans/p1': () => json({ sideName: 'Task Force Raven', eventName: 'OP: KESTREL RIDGE' }),
      }),
    )
    renderAt('/plans/p1/map/edit')
    expect(await screen.findByTestId('vendored-editor')).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'Map · Task Force Raven · OP: KESTREL RIDGE' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Done' })).toBeInTheDocument()
    expect(screen.getByTestId('event-map-note')).toHaveTextContent('Planning does not show it here; Tracking does.')
  })
})
