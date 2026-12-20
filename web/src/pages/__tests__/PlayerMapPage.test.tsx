import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest'
import { screen } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import { fileKind, isInAppBrowser, type MapFile } from '@/lib/playerMap'

// MapLibre needs WebGL, which the test DOM does not have. The canvas gets the view the API sent,
// so the stub prints the point names: what the page draws is what the server let through.
vi.mock('@/components/PlayerMapCanvas', () => ({
  default: ({ view }: { view: { pois: { name: string }[] } }) => (
    <div data-testid="player-map-canvas">{view.pois.map((p) => p.name).join(',')}</div>
  ),
}))

const VIEW = {
  boundary: { type: 'Polygon', coordinates: [[[-97.8, 30.2], [-97.7, 30.2], [-97.7, 30.3], [-97.8, 30.2]]] },
  grid: { mode: 'Military', cellMeters: 100, originLatE7: null, originLonE7: null },
  pois: [{ wireId: 1, icon: 'Objective', color: 0, affiliation: 'Unknown', latE7: 1, lonE7: 1, radiusM: 0, objective: true, name: 'CP1' }],
  zones: [],
}
const FILES: MapFile[] = [
  { id: 'f1', externalUrl: null, friendlyName: 'Kestrel field map (print).pdf', contentType: 'application/pdf', isFile: true },
  { id: 'f2', externalUrl: null, friendlyName: 'Kestrel AO overlay.kmz', contentType: 'application/vnd.google-earth.kmz', isFile: true },
]
const UA = navigator.userAgent

function stub(files: MapFile[] = FILES) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/map/player': () => json(VIEW),
      'GET /plan/api/plans/p1/map-resources': () => json(files),
    }),
  )
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})
afterEach(() => Object.defineProperty(navigator, 'userAgent', { value: UA, configurable: true }))

describe('MP3: the player map view (#1030)', () => {
  it('draws what the API sent and says the board copy', async () => {
    stub()
    renderAt('/plans/p1/map/player', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player' } })
    expect(await screen.findByTestId('player-map-canvas')).toHaveTextContent('CP1')
    expect(screen.getByRole('heading', { name: 'Map' })).toBeInTheDocument()
    expect(screen.getByText('Raven · OP: KESTREL RIDGE')).toBeInTheDocument()
    expect(screen.getByTestId('tracking-card')).toHaveTextContent(
      'In the field: BLUFOR Tracking' +
        'Raven opens there when BARON sends it, and we email you. Sign in with this account and download the map before you drive out. Get BLUFOR Tracking',
    )
    expect(screen.getByRole('link', { name: 'Get BLUFOR Tracking' })).toHaveAttribute('href', '/airsoft/')
    expect(screen.getByText("Files from Raven's leaders")).toBeInTheDocument()
    expect(await screen.findByText('Kestrel field map (print).pdf')).toBeInTheDocument()
    expect(screen.getByText('KMZ · for Google Earth')).toBeInTheDocument()
    // The board's "(new Tracking work)" is a note for the builders, not for players.
    expect(screen.getByTestId('player-map')).not.toHaveTextContent(/new Tracking work/i)
  })

  it('tells a player to open Safari or Chrome only inside an in-app browser', async () => {
    stub()
    renderAt('/plans/p1/map/player', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player' } })
    expect(await screen.findByTestId('files-note')).toHaveTextContent('Tap a file to save it to this device.')
    expect(screen.getByTestId('files-note')).not.toHaveTextContent('Safari')
    // The send never reads map files, so the page must not promise them offline in Tracking (M7, #1248).
    expect(screen.getByTestId('player-map')).not.toHaveTextContent(/open offline there/i)
  })

  it('shows the Safari or Chrome hint in Facebook’s browser', async () => {
    Object.defineProperty(navigator, 'userAgent', { value: 'Mozilla/5.0 (iPhone) [FBAN/FBIOS;FBAV/450.0]', configurable: true })
    stub()
    renderAt('/plans/p1/map/player', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player' } })
    expect(await screen.findByTestId('files-note')).toHaveTextContent('In Facebook’s browser, tap ⋯ › Open in Safari or Chrome to save one.')
  })

  it('marks a leaders-only file for the squad leader who can see it (#1248)', async () => {
    // The API sends these to squad leaders and up only; MapResourceTests proves a plain player never gets one.
    stub([{ ...FILES[0], leadersOnly: true }, FILES[1]])
    renderAt('/plans/p1/map/player', { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    expect(await screen.findByText('PDF · Leaders only')).toBeInTheDocument()
    expect(screen.getByText('KMZ · for Google Earth')).toBeInTheDocument()
  })

  it('says the side is in Tracking once it is sent', async () => {
    stub([])
    renderAt('/plans/p1/map/player', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player', facts: { ...DEFAULT_OVERVIEW.facts, status: 'InTracking' } } })
    expect(await screen.findByTestId('tracking-card')).toHaveTextContent('Raven is in Tracking now.')
    expect(await screen.findByText('No map files yet.')).toBeInTheDocument()
    expect(screen.queryByTestId('files-note')).not.toBeInTheDocument()
  })
})

describe('in-app browser and file kind', () => {
  it('knows the in-app browsers and not the real ones', () => {
    expect(isInAppBrowser('Mozilla/5.0 (iPhone) [FBAN/FBIOS;FBAV/450.0]')).toBe(true)
    expect(isInAppBrowser('Mozilla/5.0 (Linux; Android 14) Instagram 300.0')).toBe(true)
    expect(isInAppBrowser('Mozilla/5.0 (iPhone) Version/17.0 Mobile/15E148 Safari/604.1')).toBe(false)
    expect(isInAppBrowser('Mozilla/5.0 (Linux; Android 14) Chrome/120.0 Mobile Safari/537.36')).toBe(false)
  })

  it('names the file type as the board does', () => {
    const f = (friendlyName: string, contentType: string | null, isFile = true): MapFile => ({ id: 'x', externalUrl: null, friendlyName, contentType, isFile })
    expect(fileKind(f('a.pdf', 'application/pdf'))).toBe('PDF')
    expect(fileKind(f('b.png', 'image/png'))).toBe('PNG')
    expect(fileKind(f('c.jpeg', 'image/jpeg'))).toBe('JPG')
    expect(fileKind(f('d.kmz', 'application/vnd.google-earth.kmz'))).toBe('KMZ · for Google Earth')
    expect(fileKind(f('e', null, false))).toBe('Link')
  })
})
