import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const API = '/plan/api/plans/p1'

const HOME = {
  sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-12-12', endsOn: '2099-12-13', startsAtTime: '09:00:00', gateOpensAtTime: '06:30:00',
  gateOpensAt: '2099-12-12T12:30:00+00:00', status: 'Recruiting',
  name: 'Dana Ruiz', callsign: 'VIPER', role: 'Squad leader', unitRole: 'SquadLeader',
  platoonName: '1st Platoon “Hammer”', squadName: '1-1 Viper', platoonLeader: 'KNOX', factionLeader: 'BARON',
  squad: [
    { name: 'Dana Ruiz', callsign: 'VIPER', role: 'Squad leader', isMe: true, askedToMove: false },
    { name: 'Al Diaz', callsign: 'WREN', role: null, isMe: false, askedToMove: true },
  ],
  nets: [{ name: 'Viper', unitName: '1-1 Viper', primary: 'FRS 8', alternate: null }, { name: 'Hammer', unitName: '1st Platoon', primary: 'FRS 1', alternate: 'FRS 2' }],
  announcements: [{ subject: 'Gate moves to 06:30 Saturday', body: 'Game start does not change.', sentAt: '2026-12-05T00:00:00Z' }],
  changeRequestPending: false,
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (home: object = HOME, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      [`GET ${API}/my-home`]: () => json(home),
      ...extra,
    }),
  )
  renderAt('/plans/p1/home')
}

describe('P05/P06: My assignment (#1037)', () => {
  it('shows the unit, the gate countdown, the squad, the nets and the news', async () => {
    mount()
    const unit = await screen.findByTestId('unit-card')
    expect(within(unit).getByText('1-1 Viper')).toBeInTheDocument()
    expect(within(unit).getByText('Squad leader')).toBeInTheDocument()
    expect(within(unit).getByText('Platoon leader KNOX · faction leader BARON · 2 in your squad')).toBeInTheDocument()

    const countdown = screen.getByTestId('countdown')
    expect(within(countdown).getByText(/^\d+d \d\d:\d\d:\d\d$/)).toBeInTheDocument()
    expect(within(countdown).getByText('Sat Dec 12, 06:30 · game starts 09:00')).toBeInTheDocument()

    const squad = screen.getByTestId('squad')
    expect(within(squad).getAllByRole('listitem')).toHaveLength(2)
    expect(within(squad).getByText('asked to move')).toBeInTheDocument()
    expect(within(screen.getByTestId('nets')).getAllByRole('listitem')).toHaveLength(2)
    expect(screen.getByText('Gate moves to 06:30 Saturday')).toBeInTheDocument()
    expect(screen.getByText(/When BARON sends Raven to BLUFOR Tracking/)).toBeInTheDocument()
  })

  it('asks before it gives up the place, then gives it up', async () => {
    let gaveUp = false
    mount(HOME, {
      [`POST ${API}/give-up-place`]: () => {
        gaveUp = true
        return new Response(null, { status: 204 })
      },
    })
    const [first] = await screen.findAllByRole('button', { name: "I can't come: give up my place" })
    await userEvent.click(first)
    const box = screen.getByTestId('give-up')
    expect(within(box).getByText(/Playing for OPFOR instead\? Give up your place here first\./)).toBeInTheDocument()
    expect(gaveUp).toBe(false)
    await userEvent.click(within(box).getByRole('button', { name: 'Give up my place' }))
    await vi.waitFor(() => expect(gaveUp).toBe(true))
  })

  it('links to the request page for a squad change', async () => {
    mount()
    const links = await screen.findAllByRole('link', { name: /Ask to change squad/ })
    expect(links[0]).toHaveAttribute('href', '/plans/p1/request-change')
  })

  it('says so to somebody with no place on the side', async () => {
    mount(HOME, { [`GET ${API}/my-home`]: () => json({ error: 'x', reason: 'notOnRoster' }, 404) })
    expect(await screen.findByText('You do not have a place on this side.')).toBeInTheDocument()
  })
})

describe('P05: the player page carries the app links too (#1385)', () => {
  it('shows "Get BLUFOR Tracking" with the server links', async () => {
    ;(await import('@/lib/storeLinks')).resetStoreLinks()
    mount(HOME, { 'GET /plan/api/store-links': () => json({ appStore: 'https://apps.apple.com/app/x', playStore: 'https://play.google.com/store/apps/details?id=x' }) })
    const card = await screen.findByTestId('get-tracking')
    expect(within(card).getByRole('link', { name: 'App Store' })).toHaveAttribute('href', 'https://apps.apple.com/app/x')
    expect(within(card).getByRole('link', { name: 'Google Play' })).toHaveAttribute('href', 'https://play.google.com/store/apps/details?id=x')
    expect(card).toHaveTextContent('when BARON sends Raven')
  })
})
