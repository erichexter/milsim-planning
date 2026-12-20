import { describe, expect, it, vi, beforeEach } from 'vitest'
import { act, screen } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

// MapLibre needs WebGL, which the test DOM does not have; the editor itself is Tracking's and is
// exercised by the Playwright draw test against the real stack.
vi.mock('@/vendor/map-editor/Editor', () => ({
  // A half-drawn shape lives in the editor's own state; a text box stands in for it.
  default: () => <input data-testid="vendored-editor" aria-label="draft shape" />,
}))

function setOnline(online: boolean) {
  Object.defineProperty(navigator, 'onLine', { configurable: true, get: () => online })
  window.dispatchEvent(new Event(online ? 'online' : 'offline'))
}

beforeEach(() => {
  setOnline(true)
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

  it('pauses editing with a clear state while offline, keeps the draft, and resumes online', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/map/trace': () => new Response(null, { status: 204 }),
      }),
    )
    renderAt('/plans/p1/map/edit')
    const editor = (await screen.findByTestId('vendored-editor')) as HTMLInputElement
    const body = screen.getByTestId('map-editor-body')
    // Control: online, the editor takes input and says it saves as you go.
    expect(body).not.toHaveAttribute('inert')
    expect(screen.queryByTestId('map-paused')).not.toBeInTheDocument()
    editor.value = 'half-drawn zone'

    act(() => setOnline(false))
    expect(await screen.findByTestId('map-paused')).toHaveTextContent('Map editing is paused while you are offline')
    expect(screen.getByTestId('map-paused-state')).toHaveTextContent('Paused · offline')
    expect(screen.queryByText('Saves as you go')).not.toBeInTheDocument()
    expect(screen.getByTestId('map-editor-body')).toHaveAttribute('inert')
    // Nothing lost: the editor stayed mounted, so the draft is still there.
    expect(screen.getByTestId('vendored-editor')).toBe(editor)
    expect(editor.value).toBe('half-drawn zone')
    // Done stays usable: it is outside the paused part.
    expect(screen.getByRole('link', { name: 'Done' }).closest('[inert]')).toBeNull()

    act(() => setOnline(true))
    expect(await screen.findByText('Saves as you go')).toBeInTheDocument()
    expect(screen.queryByTestId('map-paused')).not.toBeInTheDocument()
    expect(screen.getByTestId('map-editor-body')).not.toHaveAttribute('inert')
    expect((screen.getByTestId('vendored-editor') as HTMLInputElement).value).toBe('half-drawn zone')
  })
})
