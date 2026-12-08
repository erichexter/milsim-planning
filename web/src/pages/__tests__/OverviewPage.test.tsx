import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const OVERVIEW = {
  planId: 'p1',
  myRole: 'owner',
  myCallsign: null,
  facts: {
    eventName: 'OP: KESTREL RIDGE',
    sideName: 'Task Force Raven',
    shortName: 'Raven',
    sideColor: '#2EC4B6',
    status: 'Recruiting',
    opforName: 'OPFOR',
    startsOn: '2026-12-12',
    endsOn: '2026-12-13',
    fieldName: 'Kestrel Ranch',
    eventSiteUrl: null,
    joinSlug: 'raven-kestrel-ridge',
    gateOpensAtTime: '06:30:00',
    startsAtTime: '09:00:00',
    endsAtTime: '13:00:00',
    timeZone: 'America/Chicago',
  },
  counts: { signedUp: 164, cap: 200, inASquad: 138, notAssigned: 26, changeRequestsWaiting: 3, daysToEvent: 7 },
  leaders: [
    { accountId: '1', name: 'Chris Tan', callsign: 'BARON', roleLabel: 'Faction leader' },
    { accountId: '2', name: 'Jo Park', callsign: 'ATLAS', roleLabel: 'Co-leader' },
  ],
  leaderTotal: 2,
  activity: [{ text: 'BARON started the plan', icon: 'flag', at: new Date().toISOString(), via: 'web' }],
  readiness: [
    { key: 'facts', title: 'Event facts', state: 'ok', detail: 'Dec 12–13 · Kestrel Ranch', actionLabel: 'Edit', actionPath: 'settings' },
    { key: 'recruiting', title: 'Recruiting', state: 'ok', detail: '164 on Raven', actionLabel: 'Open', actionPath: 'recruiting' },
    { key: 'roster', title: 'Roster', state: 'warn', detail: '164 signed up · 138 in a squad · 26 not assigned', actionLabel: 'Assign 26', actionPath: 'roster' },
  ],
  sendAvailable: false,
}

const mount = (overview: object = OVERVIEW, account: object = ACCOUNT, route = '/plans/p1') => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(account) }),
  )
  renderAt(route, { overview })
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('Faction overview E01 (#1009)', () => {
  it('shows the four counts the board shows', async () => {
    mount()
    const signedUp = await screen.findByTestId('stat-signed-up')
    expect(signedUp).toHaveTextContent('164')
    expect(signedUp).toHaveTextContent('of 200 Raven places')

    const overview = screen.getByTestId('overview')
    expect(overview).toHaveTextContent('138')
    expect(overview).toHaveTextContent('26 not assigned yet')
    expect(overview).toHaveTextContent('3')
    expect(overview).toHaveTextContent('waiting for you')
    expect(overview).toHaveTextContent('7')
  })

  it('hides readiness rows for features not built yet', async () => {
    // #1009 acceptance: Units, Briefing, Map and Radio get no row until they exist.
    mount()
    const readiness = await screen.findByTestId('readiness')
    expect(readiness).toHaveTextContent('Event facts')
    expect(readiness).toHaveTextContent('Recruiting')
    expect(readiness).toHaveTextContent('Roster')
    expect(readiness).not.toHaveTextContent('Briefing')
    expect(readiness).not.toHaveTextContent('Radio')
  })

  it('points staff at the send, and never says the send is not built (M2 review M4)', async () => {
    mount()
    const readiness = await screen.findByTestId('readiness')
    // The send shipped in G01 (#1050). The landing page shows this card, so a stale line is a false claim.
    expect(readiness).not.toHaveTextContent(/later update/i)
    const send = within(readiness).getByRole('link', { name: 'Check and send Raven to Tracking' })
    expect(send).toHaveAttribute('href', '/plans/p1/send')
  })

  it('gives a unit leader the send line as text, not a link they cannot use', async () => {
    mount({ ...OVERVIEW, myRole: 'squadLeader' })
    const readiness = await screen.findByTestId('readiness')
    expect(readiness).not.toHaveTextContent(/later update/i)
    expect(readiness).toHaveTextContent('The faction leader sends Raven to Tracking.')
    expect(within(readiness).queryByRole('link', { name: /send/i })).not.toBeInTheDocument()
  })

  it('lists the leaders and offers Manage to a leader', async () => {
    mount()
    const leaders = await screen.findByTestId('leaders')
    expect(leaders).toHaveTextContent('BARON')
    expect(leaders).toHaveTextContent('Faction leader')
    expect(leaders).toHaveTextContent('ATLAS')
    expect(within(leaders).getByRole('link', { name: 'Manage' })).toBeInTheDocument()
  })

  it('shows the recent activity as a sentence, not a machine code', async () => {
    mount()
    const activity = await screen.findByTestId('activity')
    expect(activity).toHaveTextContent('BARON started the plan')
  })

  it('leaves out the days-to-event number when there is no date', async () => {
    mount({ ...OVERVIEW, counts: { ...OVERVIEW.counts, daysToEvent: null } })
    const overview = await screen.findByTestId('overview')
    expect(overview).toHaveTextContent('Days to the event')
    expect(overview).toHaveTextContent('—') // an em dash, not a 0
  })
})

describe('E03 no access (#1009)', () => {
  const VIPER = { ...ACCOUNT, id: '3', email: 'dana.ruiz@example.com', displayName: 'Dana Ruiz' }
  const AS_LEADER = { ...OVERVIEW, myRole: 'squadLeader', myCallsign: 'VIPER' }

  it('shows the E03 card when a unit leader opens an edit route', async () => {
    mount(AS_LEADER, VIPER, '/plans/p1/recruiting')
    const card = await screen.findByTestId('plan-no-access')
    expect(within(card).getByTestId('no-access-heading')).toHaveTextContent('Roster editing is for BARON and his co-leaders')
    expect(card).toHaveTextContent('a squad leader in Task Force Raven')
    expect(within(card).getByRole('link', { name: 'View roster' })).toBeInTheDocument()
    // The "signed in as …" line waits for the account query, which arrives after the card mounts.
    await expect.poll(() => card.textContent).toContain('Dana Ruiz (VIPER)')
  })

  it('lets a co-leader through to the edit route', async () => {
    // The control: "no access for everyone" must not pass as the guard.
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/recruiting': () =>
          json({ sideName: 'Raven', slug: null, isOpen: false, closesAt: null, openCount: 0, onTheSide: 0, waitingForApproval: 0, waitlisted: 0, placesToClaim: 0, cap: 200, waitlistWhenFull: true, approveOffListJoins: true }),
      }),
    )
    renderAt('/plans/p1/recruiting', { overview: { ...OVERVIEW, myRole: 'coLeader' } })
    expect(await screen.findByTestId('recruiting')).toBeInTheDocument()
    expect(screen.queryByTestId('plan-no-access')).not.toBeInTheDocument()
  })
})
