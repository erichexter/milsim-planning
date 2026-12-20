import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { TrackingStatusView } from '@/lib/api'

const VIEW: TrackingStatusView = {
  sent: true,
  stateWord: 'In Tracking',
  sideName: 'Raven',
  sentAt: '2026-12-11T18:00:00Z',
  gameName: 'OP: KESTREL RIDGE',
  startsAt: '2026-12-12T15:00:00Z',
  timeZone: 'America/Chicago',
  gameState: 'Scheduled',
  read: 'ok',
  readProblem: null,
  inTracking: 164,
  emailed: 141,
  notConfirmed: 23,
  gameDay: null,
  walkUp: { hint: '…2RQX', joinUrl: 'https://tracking.example/join?c=K7MP-2RQX', maxUses: 181, uses: 22, expiresAt: '2026-12-13T15:00:00Z', usable: true },
  pending: [{ kind: 'roster', count: 2 }, { kind: 'map', count: 1 }],
  runners: 'everyPlayer',
  coverage: null,
  players: [
    { playerId: 'pl1', name: 'Kai Lund', callsign: 'KITE', email: 'sent', emailedAt: '2026-12-11T18:01:00Z' },
    { playerId: 'pl2', name: 'Sam Cole', callsign: 'MAKO', email: 'failed', emailedAt: null },
  ],
}

function show(view: Partial<TrackingStatusView> = {}, status = 200) {
  const calls: string[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/tracking': () => json({ ...VIEW, ...view }, status),
      'PUT /plan/api/plans/p1/send/trackers/kai': () => { calls.push('mark kai'); return json({ setting: 'onePerSquad', marked: [] }) },
      'POST /plan/api/plans/p1/send/emails/kai/resend': () => { calls.push('resend kai'); return json({ playerId: 'kai', state: 'sent' }) },
      'POST /plan/api/plans/p1/send/emails/pl1/resend': () => { calls.push('resend pl1'); return json({ playerId: 'pl1', state: 'sent' }) },
    }),
  )
  renderAt('/plans/p1/tracking')
  return calls
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G03: the side in Tracking (#1056)', () => {
  it('"Open in Tracking" opens this side\'s game, not the Games list (#1372)', async () => {
    show({ trackingEventId: '7b0c6f3e-1111-4222-8333-944455556666' })
    const open = await screen.findByRole('link', { name: 'Open in Tracking' })
    expect(open).toHaveAttribute('href', '/airsoft/events/7b0c6f3e-1111-4222-8333-944455556666')
  })

  it('"Open in Tracking" falls back to the Games list when the game id is not known', async () => {
    show({ trackingEventId: null })
    expect(await screen.findByRole('link', { name: 'Open in Tracking' })).toHaveAttribute('href', '/airsoft/')
  })

  it('shows the roster Tracking holds, the mails sent and the unconfirmed emails', async () => {
    show()
    expect(await screen.findByRole('heading', { name: 'Raven in BLUFOR Tracking' })).toBeInTheDocument()
    expect(screen.getByTestId('in-tracking')).toHaveTextContent('164')
    expect(screen.getByTestId('emailed')).toHaveTextContent('141')
    expect(screen.getByTestId('not-confirmed')).toHaveTextContent('23')
  })

  it('before game day draws no signed-in or checked-in count and says why', async () => {
    show()
    await screen.findByTestId('tracking-page')
    expect(screen.queryByTestId('checked-in')).toBeNull()
    expect(screen.queryByText(/signed in/i)).toBeNull()
    expect(screen.getByTestId('no-signin-note')).toHaveTextContent('only on game day')
  })

  it('on game day shows the checked-in count the server gave', async () => {
    show({ gameDay: { checkedIn: 132, total: 164 } })
    expect(await screen.findByTestId('checked-in')).toHaveTextContent('132 of 164 checked in')
    expect(screen.queryByTestId('no-signin-note')).toBeNull()
  })

  it('before game day the card subtitle says before game day (#1212)', async () => {
    show()
    expect(await screen.findByTestId('players-subtitle')).toHaveTextContent('From BLUFOR Tracking · before game day')
  })

  it('on game day the card subtitle does not say before game day (#1212)', async () => {
    show({ gameDay: { checkedIn: 132, total: 164 } })
    const sub = await screen.findByTestId('players-subtitle')
    expect(sub).toHaveTextContent('From BLUFOR Tracking · game day')
    expect(sub).not.toHaveTextContent(/before game day/i)
  })

  it.each([['In Tracking'], ['Live in Tracking']])('uses the state word %s', async (word) => {
    show({ stateWord: word })
    expect(await screen.findByTestId('state-word')).toHaveTextContent(new RegExp(`^${word}$`))
  })

  it('shows the code’s uses and expiry and the join link, and does not claim Planning cannot show it', async () => {
    show()
    const code = await screen.findByTestId('walk-up-code')
    expect(code).toHaveTextContent('22 of 181 uses')
    expect(code).toHaveTextContent('Until')
    expect(screen.getByTestId('walk-up-link')).toHaveTextContent('https://tracking.example/join?c=K7MP-2RQX')
    expect(screen.getByTestId('walk-up')).not.toHaveTextContent('Planning cannot show it again')
  })

  it('says so when the link was not kept (a code made before #1271)', async () => {
    show({ walkUp: { ...VIEW.walkUp!, joinUrl: null } })
    await screen.findByTestId('walk-up-code')
    expect(screen.queryByTestId('walk-up-link')).toBeNull()
    expect(screen.getByTestId('walk-up')).toHaveTextContent('made before Planning kept the link')
  })

  it('hides "Review and send" for a withdrawn side', async () => {
    show({ planEnded: true })
    await screen.findByTestId('tracking-page')
    expect(screen.queryByTestId('pending')).toBeNull()
  })

  it('counts the changes not in Tracking yet and opens the list with "Review and send"', async () => {
    show()
    const banner = await screen.findByTestId('pending')
    expect(banner).toHaveTextContent('3 changes are not in Tracking yet')
    expect(banner).toHaveTextContent('2 roster · 1 map')
    expect(within(banner).getByRole('button', { name: 'Review and send' })).toBeEnabled()
  })

  it('has no change banner when nothing changed since the send', async () => {
    show({ pending: [] })
    await screen.findByTestId('tracking-page')
    expect(screen.queryByTestId('pending')).toBeNull()
  })

  it('resends to the one player picked and says it went out', async () => {
    const calls = show()
    await screen.findByTestId('players')
    const send = screen.getByTestId('resend')
    expect(send).toBeDisabled()
    await userEvent.selectOptions(screen.getByLabelText('Resend our email to one player'), 'pl1')
    await userEvent.click(send)
    expect(await screen.findByTestId('resend-result')).toHaveTextContent('The email went out again.')
    expect(calls).toEqual(['resend pl1'])
  })

  it('shows a dash and a notice, not a made-up number, when Tracking could not be read', async () => {
    show({ read: 'unavailable', readProblem: 'BLUFOR Tracking did not answer.', inTracking: null, walkUp: null })
    expect(await screen.findByTestId('read-problem')).toHaveTextContent('BLUFOR Tracking did not answer.')
    expect(screen.getByTestId('in-tracking')).toHaveTextContent('–')
    expect(screen.getByTestId('emailed')).toHaveTextContent('141')
  })

  it('says the side is not in Tracking before the first send', async () => {
    show({ sent: false })
    expect(await screen.findByRole('heading', { name: 'Raven is not in BLUFOR Tracking yet' })).toBeInTheDocument()
  })

  it('tells a person without access that only leaders can see it', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/send/tracking': () => json({ title: 'Forbidden' }, 403),
      }),
    )
    renderAt('/plans/p1/tracking')
    expect(await screen.findByText('Only the faction leader and co-leaders can see this.')).toBeInTheDocument()
  })

  it('counts squads with a tracker and names the leader of a squad with none, when the side runs one per squad (#1207)', async () => {
    show({
      runners: 'onePerSquad',
      coverage: {
        setting: 'onePerSquad', basis: 'tracking', covered: 7, total: 9,
        squads: [
          { squadId: 's1', squad: '1-1 Viper', platoon: '1st Platoon', covered: true, trackers: 1, leader: 'VIPER', leaderPlayerId: null, members: [] },
          { squadId: 's2', squad: '1-2 Cobra', platoon: '1st Platoon', covered: false, trackers: 0, leader: 'COBRA 6', leaderPlayerId: null, members: [] },
          { squadId: 's3', squad: '1-3 Mamba', platoon: '1st Platoon', covered: false, trackers: 0, leader: null, leaderPlayerId: null, members: [] },
        ],
      },
    })
    expect(await screen.findByTestId('squads-covered')).toHaveTextContent('7 of 9')
    const none = screen.getByTestId('squads-none')
    expect(within(none).getAllByRole('listitem')).toHaveLength(2)
    expect(none).toHaveTextContent('1-2 Cobra · 1st Platoon · ask COBRA 6')
    expect(none).toHaveTextContent('1-3 Mamba · 1st Platoon · no squad leader yet')
    expect(none).not.toHaveTextContent('1-1 Viper')
  })

  it('shows no squad card when every player runs Tracking (#1207)', async () => {
    show()
    await screen.findByTestId('players')
    expect(screen.queryByTestId('squads')).not.toBeInTheDocument()
  })

  it('marks a tracker in a squad with none, on G03 as on G05 (#1219)', async () => {
    const calls = show({
      runners: 'onePerSquad',
      coverage: {
        setting: 'onePerSquad', basis: 'tracking', covered: 1, total: 3,
        squads: [
          { squadId: 's1', squad: '1-1 Viper', platoon: '1st Platoon', covered: true, trackers: 1, leader: 'VIPER', leaderPlayerId: null,
            members: [{ playerId: 'amy', name: 'Amy Hale', isTracker: false, isLeader: false }] },
          { squadId: 's2', squad: '1-2 Cobra', platoon: '1st Platoon', covered: false, trackers: 0, leader: 'COBRA 6', leaderPlayerId: null,
            members: [{ playerId: 'kai', name: 'Kai Lund', isTracker: false, isLeader: false }] },
          { squadId: 's3', squad: '1-3 Mamba', platoon: '1st Platoon', covered: false, trackers: 0, leader: null, leaderPlayerId: null, members: [] },
        ],
      },
    })
    await userEvent.selectOptions(await screen.findByLabelText('Mark a tracker in 1-2 Cobra'), 'kai')
    await userEvent.click(screen.getByRole('button', { name: 'Mark' }))
    await vi.waitFor(() => expect(calls).toEqual(['mark kai']))
    // Control: a covered squad and a squad with nobody to mark offer no control.
    expect(screen.queryByLabelText('Mark a tracker in 1-1 Viper')).toBeNull()
    expect(screen.queryByLabelText('Mark a tracker in 1-3 Mamba')).toBeNull()

    // M1c review M8: Kai already got the event mail, so the page offers the app mail. No mail goes until the leader asks.
    expect(await screen.findByTestId('mail-offer')).toHaveTextContent('Marked Kai Lund')
    expect(calls).toEqual(['mark kai'])
    await userEvent.click(screen.getByRole('button', { name: 'Mail Kai Lund the app links' }))
    await vi.waitFor(() => expect(calls).toEqual(['mark kai', 'resend kai']))
    expect(await screen.findByText('The app email went out.')).toBeInTheDocument()
  })

  it('says so when the mark does not save (#1219)', async () => {
    vi.restoreAllMocks()
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/send/tracking': () => json({ ...VIEW, runners: 'onePerSquad', coverage: {
          setting: 'onePerSquad', basis: 'tracking', covered: 0, total: 1,
          squads: [{ squadId: 's2', squad: '1-2 Cobra', platoon: '1st Platoon', covered: false, trackers: 0, leader: null, leaderPlayerId: null,
            members: [{ playerId: 'kai', name: 'Kai Lund', isTracker: false, isLeader: false }] }] } }),
        'PUT /plan/api/plans/p1/send/trackers/kai': () => json({ title: 'Not found' }, 404),
      }),
    )
    renderAt('/plans/p1/tracking')
    await userEvent.selectOptions(await screen.findByLabelText('Mark a tracker in 1-2 Cobra'), 'kai')
    await userEvent.click(screen.getByRole('button', { name: 'Mark' }))
    expect(await screen.findByTestId('squads-error')).toBeInTheDocument()
  })
})
