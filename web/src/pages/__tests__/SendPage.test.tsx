import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { SendCheck, SendCheckRow, SendJobView } from '@/lib/api'

const row = (key: string, state: SendCheckRow['state'], title: string, detail: string, extra: Partial<SendCheckRow> = {}): SendCheckRow =>
  ({ key, state, title, detail, actionLabel: null, actionPath: null, items: [], ...extra })

const G09 = ['Emergency contacts', 'Ticket numbers', 'Join answers', 'Change requests', 'Announcements', 'The trace layer', 'Leaders-only points', 'Co-leaders-only sections', 'Unclaimed places']

const CHECK: SendCheck = {
  heading: { sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE', opforName: 'OPFOR' },
  readiness: { requiredTotal: 8, requiredReady: 7, toLookAt: 2, text: '7 of 8 ready' },
  canSend: false,
  required: [
    row('ao', 'ok', 'AO boundary', 'Drawn · 2.4 km²'),
    row('callsigns', 'fail', 'Callsigns unique and storable', '2 callsigns to fix. The send waits until every callsign is unique and storable.',
      { actionLabel: 'Fix', actionPath: 'roster', items: ['VIPER is used by 2 players', 'Sam Cole has no callsign'] }),
  ],
  recommended: [
    row('unconfirmed', 'warn', '23 emails not confirmed', 'Sent as players with no role until they confirm.', { actionLabel: 'Remind', actionPath: 'roster', items: ['VIPER', 'MAKO'] }),
    row('radio:FRS 3', 'warn', 'FRS 3 is used by two Raven nets', 'Anvil and Spear.', { actionLabel: 'Fix', actionPath: 'radio' }),
  ],
  preview: [
    { key: 'game', title: '1 game: OP: KESTREL RIDGE · Raven', detail: 'Owned by the sender. Only Raven (Task Force Raven): OPFOR is not in it and never needs BLUFOR.' },
    { key: 'start', title: 'Start time', detail: 'Sat Dec 12, 09:00. The end time and the time zone stay in Planning.' },
  ],
  notSent: G09.map((label, i) => ({ key: `k${i}`, label, detail: label === 'The trace layer' ? 'kestrel-field-map.pdf' : null })),
}

function show(check: SendCheck, games: unknown = { games: [] }, gamesStatus = 200, extra: Record<string, () => Response> = {}) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send': () => new Response(null, { status: 204 }),
      'GET /plan/api/plans/p1/send/check': () => json(check),
      'GET /plan/api/plans/p1/send/games': () => json(games, gamesStatus),
      'GET /plan/api/plans/p1/send/tracking-runners': () => json({ setting: 'onePerSquad', marked: [] }),
      ...extra,
    }),
  )
  renderAt('/plans/p1/send')
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G01: the send check and preview (#1050)', () => {
  it('says what the page is for, in the board words, and names the side', async () => {
    show(CHECK)
    expect(await screen.findByRole('heading', { name: 'Send Raven to BLUFOR Tracking' })).toBeInTheDocument()
    expect(screen.getByText(/Creates Raven.s game in BLUFOR Tracking from this plan\. Only Raven is sent\./)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'What Raven’s game in BLUFOR Tracking gets' })).toBeInTheDocument()
  })

  it('shows required rows as ok or failing and recommended rows as things to look at', async () => {
    show(CHECK)
    await screen.findByTestId('check')
    expect(screen.getByTestId('row-ao')).toHaveAttribute('data-state', 'ok')
    expect(screen.getByTestId('row-callsigns')).toHaveAttribute('data-state', 'fail')
    expect(screen.getByTestId('row-unconfirmed')).toHaveAttribute('data-state', 'warn')
    expect(within(screen.getByTestId('row-callsigns')).getByLabelText('Fix before sending')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Required' })).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Recommended' })).toBeInTheDocument()
    expect(screen.getByTestId('readiness-text')).toHaveTextContent('7 of 8 ready')
  })

  it('lists the people behind a count, so "sent with no role" names them', async () => {
    show(CHECK)
    const unconfirmed = await screen.findByTestId('row-unconfirmed')
    expect(within(unconfirmed).getByText('Sent as players with no role until they confirm.')).toBeInTheDocument()
    expect(screen.getByTestId('items-unconfirmed')).toHaveTextContent('VIPER · MAKO')
    expect(screen.getByTestId('items-callsigns')).toHaveTextContent('VIPER is used by 2 players · Sam Cole has no callsign')
  })

  it('links each row to the screen that fixes it', async () => {
    show(CHECK)
    const fix = within(await screen.findByTestId('row-callsigns')).getByRole('link', { name: 'Fix' })
    expect(fix).toHaveAttribute('href', '/plans/p1/roster')
    expect(within(screen.getByTestId('row-radio:FRS 3')).getByRole('link', { name: 'Fix' })).toHaveAttribute('href', '/plans/p1/radio')
  })

  it('blocks Continue while a required row fails, and says how many', async () => {
    show(CHECK)
    const button = await screen.findByTestId('continue')
    expect(button).toBeDisabled()
    expect(screen.getByTestId('continue-note')).toHaveTextContent('Fix the 1 required row marked above first.')
  })

  it('enables Continue when all is ready, and keeps it off while a required row fails', async () => {
    show({ ...CHECK, canSend: true, required: [CHECK.required[0]], readiness: { requiredTotal: 1, requiredReady: 1, toLookAt: 0, text: 'Ready' } })
    await screen.findByTestId('check')
    expect(screen.getByTestId('continue')).toBeEnabled()
    expect(screen.getByTestId('continue-note')).toHaveTextContent('Everything required is ready.')
  })

  it('lists what is not sent in the order and words of G09, with what Planning can count', async () => {
    show(CHECK)
    const box = await screen.findByTestId('not-sent')
    expect(box).toHaveTextContent(
      'Tracking gets each player’s email to match their account. Never sent: emergency contacts, ticket numbers, join answers, change requests, announcements, the trace layer, leaders-only points, co-leaders-only sections, unclaimed places.',
    )
    expect(screen.getByTestId('held-back')).toHaveTextContent('The trace layer: kestrel-field-map.pdf')
  })

  it('calls the opposing side what the plan calls it, and shows no internal label', async () => {
    show(CHECK)
    await screen.findByTestId('preview')
    expect(screen.getByTestId('preview')).toHaveTextContent('OPFOR is not in it and never needs BLUFOR.')
    const text = screen.getByTestId('send-page').textContent ?? ''
    // The board's own builder notes ("NEW TRACKING WORK") are not copy for a leader.
    expect(text).not.toMatch(/new tracking work|planning work|\bT1\b|\bG0\d\b|#\d{3,}/i)
  })

  it('offers a new game, the games the sender owns, and when, with the board defaults', async () => {
    show(CHECK, { games: [{ id: 'g1', name: 'Raven test game', startsAt: '2026-11-30T15:00:00+00:00', state: 'Scheduled', memberCount: 12 }] })
    expect(await screen.findByRole('radio', { name: 'A new Tracking game' })).toBeChecked()
    const owned = await screen.findByRole('radio', { name: /A Tracking game you own: Raven test game \(Nov 30\)/ })
    await userEvent.click(owned)
    expect(owned).toBeChecked()
    expect(screen.getByRole('radio', { name: 'The evening before, 18:00 (moves with the date)' })).toBeChecked()
    await userEvent.click(screen.getByRole('radio', { name: 'Now' }))
    expect(screen.getByRole('radio', { name: 'Now' })).toBeChecked()
  })

  it('previews the roster merge of an owned game on request, with the server numbers and no lowering', async () => {
    const merge = vi.fn(() => json({ gameId: 'g1', gameName: 'Raven test game', added: 3, updated: 2, unchanged: 5, keptHigherRole: 1, onlyInTracking: 0, ownerSkipped: 1, problems: [] }))
    show(CHECK, { games: [{ id: 'g1', name: 'Raven test game', startsAt: '2026-11-30T15:00:00+00:00', state: 'Scheduled', memberCount: 12 }] }, 200,
      { 'GET /plan/api/plans/p1/send/games/g1/merge': merge })
    await screen.findByRole('radio', { name: /A Tracking game you own/ })
    expect(merge, 'nothing is asked of Tracking before the click').not.toHaveBeenCalled()
    await userEvent.click(screen.getByRole('button', { name: 'Preview the roster merge' }))
    expect(await screen.findByTestId('merge-added')).toHaveTextContent('3 players added')
    expect(screen.getByTestId('merge-updated')).toHaveTextContent('2 players changed')
    expect(screen.getByTestId('merge-unchanged')).toHaveTextContent('5 players already right')
    expect(screen.getByTestId('merge-kept')).toHaveTextContent('Keeping a higher role from Tracking: 1')
    expect(screen.queryByTestId('merge-only')).not.toBeInTheDocument()
    expect(screen.getByText('Your own row is not changed. Nobody gets a lower role.')).toBeInTheDocument()
  })

  it('shows what blocks the merge and says so when the game cannot be read', async () => {
    const games = { games: [{ id: 'g1', name: 'Raven test game', startsAt: '2026-11-30T15:00:00+00:00', state: 'Scheduled', memberCount: 12 }] }
    show(CHECK, games, 200, {
      'GET /plan/api/plans/p1/send/games/g1/merge': () => json({ gameId: 'g1', gameName: 'x', added: 0, updated: 0, unchanged: 0, keptHigherRole: 0, onlyInTracking: 2, ownerSkipped: 0, problems: ['Kai: callsign too long.'] }),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Preview the roster merge' }))
    expect(await screen.findByTestId('merge-problems')).toHaveTextContent('Fix before sending: Kai: callsign too long.')
    expect(screen.getByTestId('merge-only')).toHaveTextContent('Only in Tracking, left as they are: 2')
  })

  it('still shows the check when Tracking cannot list the sender’s games', async () => {
    show(CHECK, { error: 'BLUFOR could not be reached.', reason: 'trackingUnavailable' }, 503)
    expect(await screen.findByTestId('games-error')).toHaveTextContent('Your Tracking games could not be loaded, so only a new game is offered.')
    expect(screen.getByRole('radio', { name: 'A new Tracking game' })).toBeChecked()
    expect(screen.getByTestId('row-ao')).toBeInTheDocument()
  })

  it('is for staff: a unit leader gets the E03 card, not the check', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT) }))
    renderAt('/plans/p1/send', { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    expect(await screen.findByTestId('no-access-heading')).toBeInTheDocument()
    expect(screen.queryByTestId('send-page')).not.toBeInTheDocument()
  })

  it('says so when the check cannot be loaded', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), 'GET /plan/api/plans/p1/send/check': () => json({ error: 'x', reason: 'boom' }, 500) }),
    )
    renderAt('/plans/p1/send')
    // A server fault is retried once, a second later, before the page gives up.
    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent('The check could not be loaded. Try again in a moment.')
  })
})

const JOB: SendJobView = {
  id: 'j1', state: 'stopped', mine: true, canRetry: true, kind: 'send', canDrop: false, senderName: 'BARON', error: 'Timed out.', emailed: 0,
  steps: [
    { key: 'game', title: 'Game and co-leaders', state: 'done', detail: 'OP: KESTREL RIDGE · Raven; you and ATLAS added', error: null },
    { key: 'units', title: 'Units and roster', state: 'done', detail: '5 platoons, 14 squads · 164 players', error: null },
    { key: 'map', title: 'AO boundary, grid, base layer', state: 'done', detail: "From your map, set in Raven's game", error: null },
    { key: 'points', title: 'Points and zones', state: 'failed', detail: null, error: 'Timed out after 7 of 11. Before retrying we read the points back from Tracking and match by name, so none is added twice.' },
    { key: 'briefing', title: 'Event briefing', state: 'pending', detail: null, error: null },
    { key: 'firstOrder', title: 'First order and our email', state: 'pending', detail: null, error: null },
  ],
  log: [
    { at: '2026-12-07T18:00:02Z', text: 'Raven game created' },
    { at: '2026-12-07T18:00:39Z', text: 'points timeout' },
    { at: '2026-12-07T18:00:40Z', text: 'stopped before event briefing' },
  ],
  createdAt: '2026-12-07T18:00:00Z', finishedAt: null,
}

function showJob(job: SendJobView, extra: Record<string, (init?: RequestInit) => Response> = {}) {
  const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send': () => json(job),
      'GET /plan/api/plans/p1/send/check': () => json(CHECK),
      ...extra,
    }),
  )
  renderAt('/plans/p1/send')
  return spy
}

describe('G04: a send that did not finish (#1052)', () => {
  it('says what did not arrive, in the board words, and lists the parts in order', async () => {
    showJob(JOB)
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('1 part did not arrive. Players have not been told yet.')
    expect(screen.getByTestId('send-sub')).toHaveTextContent('Retry the failed part. The invites and the first order go out when every part is in; no game is created twice.')
    expect(screen.getAllByTestId(/^part-/).map((r) => r.getAttribute('data-state'))).toEqual(['done', 'done', 'done', 'failed', 'pending', 'pending'])
    expect(screen.getByTestId('part-points')).toHaveTextContent('Timed out after 7 of 11. Before retrying we read the points back from Tracking and match by name, so none is added twice.')
    expect(screen.getByTestId('part-firstOrder')).toHaveTextContent('Waiting: sent after the parts above')
    expect(screen.getByTestId('part-units')).toHaveTextContent('5 platoons, 14 squads · 164 players')
    expect(screen.queryByText('Sending stopped')).not.toBeInTheDocument()
  })

  it('says how many players were emailed when the emails part is the one that stopped (#1274)', async () => {
    showJob({
      ...JOB,
      emailed: 3,
      steps: JOB.steps.map((s) => (s.key === 'firstOrder' ? s : { ...s, state: 'done' as const, error: null })).concat([
        { key: 'emails', title: 'Emails and walk-up code', state: 'failed', detail: null, error: '1 email did not go out (3 did). Retry the part.' },
      ]),
    })
    const heading = await screen.findByTestId('send-heading')
    expect(heading).toHaveTextContent('1 part did not arrive. 3 players were emailed.')
    expect(heading).not.toHaveTextContent('not been told')
    expect(screen.getByText('A retry mails only the players who have no email yet. Nobody is mailed twice.')).toBeInTheDocument()
    expect(screen.queryByText(/do not need to download again/)).not.toBeInTheDocument()
  })

  it('still says nobody was told when the emails part stopped before any mail went out (#1274)', async () => {
    showJob({
      ...JOB,
      emailed: 0,
      steps: [
        ...JOB.steps.map((s) => ({ ...s, state: 'done' as const, error: null as string | null })),
        { key: 'emails', title: 'Emails and walk-up code', state: 'failed' as const, detail: null, error: 'Tracking did not answer.' },
      ],
    })
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('1 part did not arrive. Players have not been told yet.')
  })

  it('shows the sending log with the times', async () => {
    showJob(JOB)
    const log = await screen.findByTestId('send-log')
    expect(within(log).getAllByRole('listitem').map((l) => l.textContent?.replace(/^\d\d:\d\d:\d\d/, ''))).toEqual(['Raven game created', 'points timeout', 'stopped before event briefing'])
    expect(within(log).getAllByText(/^\d\d:\d\d:\d\d$/)).toHaveLength(3)
  })

  it('retries the failed part and shows the send running again', async () => {
    const spy = showJob(JOB, {
      'POST /plan/api/plans/p1/send/retry': () =>
        json({ ...JOB, state: 'queued', canRetry: false, error: null, steps: JOB.steps.map((s) => (s.state === 'failed' ? { ...s, state: 'pending', error: null } : s)) }, 202),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Retry the failed part' }))
    expect(await screen.findByText('Sending Raven to BLUFOR Tracking…')).toBeInTheDocument()
    expect(spy.mock.calls.some(([u, init]) => String(u).endsWith('/send/retry') && init?.method === 'POST')).toBe(true)
    expect(screen.queryByRole('button', { name: 'Retry the failed part' })).not.toBeInTheDocument()
  })

  it('says why a retry was refused', async () => {
    showJob(JOB, { 'POST /plan/api/plans/p1/send/retry': () => json({ error: 'BLUFOR cannot keep the send token safely yet.', reason: 'keysNotPersisted' }, 503) })
    await userEvent.click(await screen.findByRole('button', { name: 'Retry the failed part' }))
    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent('BLUFOR cannot keep the send token safely yet.')
  })

  it('tells another staff member whose send it is, and offers no retry', async () => {
    showJob({ ...JOB, mine: false, canRetry: false })
    expect(await screen.findByTestId('send-sub')).toHaveTextContent("BARON's send stopped on a part that did not arrive. BARON can retry it.")
    expect(screen.queryByRole('button', { name: 'Retry the failed part' })).not.toBeInTheDocument()
    expect(screen.getByText('Only the person who started the send can retry it, because it runs as them.')).toBeInTheDocument()
  })

  it('says a send is under way, and that all arrived when it is done', async () => {
    showJob({ ...JOB, state: 'running', canRetry: false, steps: JOB.steps.map((s, i) => (i === 3 ? { ...s, state: 'running' as const, error: null } : i > 3 ? s : s)) })
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('Sending Raven to BLUFOR Tracking…')
    expect(within(screen.getByTestId('part-points')).getByLabelText('Sending')).toBeInTheDocument()
  })

  it('says the side is in Tracking when the send is done', async () => {
    showJob({ ...JOB, state: 'done', canRetry: false, finishedAt: '2026-12-07T18:05:00Z', steps: JOB.steps.map((s) => ({ ...s, state: 'done' as const, error: null, detail: 'ok' })) })
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('Raven is in BLUFOR Tracking.')
    expect(screen.queryByTestId('retry')).not.toBeInTheDocument()
  })

  it('draws a part that had nothing to send as such', async () => {
    showJob({ ...JOB, state: 'done', canRetry: false, steps: JOB.steps.map((s) => (s.key === 'briefing' ? { ...s, state: 'skipped' as const, detail: 'No sections are marked for Tracking yet.' } : { ...s, state: 'done' as const, error: null })) })
    const row = await screen.findByTestId('part-briefing')
    expect(within(row).getByLabelText('Nothing to send')).toBeInTheDocument()
    expect(row).toHaveTextContent('No sections are marked for Tracking yet.')
  })
})

// ── G02 and G02b (#1054) ─────────────────────────────────────────────────────────────────────

const READY: SendCheck = {
  ...CHECK, canSend: true, required: [CHECK.required[0]], readiness: { requiredTotal: 1, requiredReady: 1, toLookAt: 0, text: 'Ready' },
  heading: { ...CHECK.heading, eveningLabel: 'Fri Dec 11, 18:00', eveningPassed: false },
}

const SCHEDULED: SendJobView = {
  ...JOB, state: 'scheduled', canRetry: false, error: null, log: [],
  steps: JOB.steps.map((s) => ({ ...s, state: 'pending' as const, detail: null, error: null })),
  schedule: { dueAt: '2026-12-12T00:00:00Z', dueLabel: 'Fri Dec 11, 18:00', followsDate: true, zone: 'America/Chicago', holdReason: null, holdRow: null, holdAt: null, remindPlayers: false, scheduledBy: 'BARON' },
}

const calls = (spy: { mock: { calls: unknown[][] } }, verb: string, tail: string) =>
  spy.mock.calls.filter(([u, init]) => String(u).endsWith(tail) && (init as RequestInit | undefined)?.method === verb)

describe('G02: confirm the send (#1054)', () => {
  it('asks for the evening before in the board words and schedules it, with the reminder box off', async () => {
    const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/send': () => new Response(null, { status: 204 }),
        'GET /plan/api/plans/p1/send/check': () => json(READY),
        'GET /plan/api/plans/p1/send/games': () => json({ games: [] }),
        'POST /plan/api/plans/p1/send': () => json(SCHEDULED, 202),
      }),
    )
    renderAt('/plans/p1/send')
    await userEvent.click(await screen.findByTestId('continue'))
    const dialog = await screen.findByTestId('confirm-dialog')
    expect(within(dialog).getByRole('heading', { name: 'Send Raven on Fri Dec 11, 18:00?' })).toBeInTheDocument()
    expect(within(dialog).getByText(/the time moves with the date/)).toBeInTheDocument()
    expect(within(dialog).getByText('Players must download the map in Tracking.')).toBeInTheDocument()
    // #1060: G02 links Tracking's help page at the site root, outside the /plan basename.
    expect(within(dialog).getByRole('link', { name: 'Help page: download the map before you go' })).toHaveAttribute('href', '/airsoft/help/download-map')
    expect(within(dialog).getByTestId('remind')).not.toBeChecked()

    await userEvent.click(within(dialog).getByTestId('remind'))
    await userEvent.click(within(dialog).getByRole('button', { name: 'Schedule for 18:00' }))
    expect(await screen.findByTestId('send-scheduled')).toBeInTheDocument()
    const sent = calls(spy, 'POST', '/plans/p1/send')
    expect(sent).toHaveLength(1)
    expect(JSON.parse(String((sent[0][1] as RequestInit).body))).toEqual({ into: 'new', when: 'evening', remindPlayers: true })
  })

  it('sends now without the reminder box, and does not offer a schedule it cannot make', async () => {
    const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/send': () => new Response(null, { status: 204 }),
        'GET /plan/api/plans/p1/send/check': () => json({ ...READY, heading: { ...READY.heading, eveningPassed: true } }),
        'GET /plan/api/plans/p1/send/games': () => json({ games: [] }),
        'POST /plan/api/plans/p1/send': () => json({ ...JOB, state: 'queued', canRetry: false }, 202),
      }),
    )
    renderAt('/plans/p1/send')
    await userEvent.click(await screen.findByTestId('continue'))
    const dialog = await screen.findByTestId('confirm-dialog')
    expect(within(dialog).getByText(/The evening before has passed/)).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: 'Schedule for 18:00' })).toBeDisabled()
    await userEvent.click(screen.getByRole('button', { name: 'Back' }))
    await userEvent.click(screen.getByRole('radio', { name: 'Now' }))
    await userEvent.click(screen.getByTestId('continue'))
    expect(screen.queryByTestId('remind')).not.toBeInTheDocument()
    await userEvent.click(await screen.findByRole('button', { name: 'Send now' }))
    await screen.findByTestId('send-progress')
    expect(JSON.parse(String((calls(spy, 'POST', '/plans/p1/send')[0][1] as RequestInit).body))).toEqual({ into: 'new', when: 'now', remindPlayers: false })
  })

  it('says in words why the server refused, and sent nothing', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/send': () => new Response(null, { status: 204 }),
        'GET /plan/api/plans/p1/send/check': () => json(READY),
        'GET /plan/api/plans/p1/send/games': () => json({ games: [] }),
        'POST /plan/api/plans/p1/send': () => json({ error: 'Sending to BLUFOR Tracking is not open yet.', reason: 'sendNotOpen' }, 503),
      }),
    )
    renderAt('/plans/p1/send')
    await userEvent.click(await screen.findByTestId('continue'))
    await userEvent.click(await screen.findByRole('button', { name: 'Schedule for 18:00' }))
    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent('Sending to BLUFOR Tracking is not open yet.')
  })
})

describe('G02b: a scheduled send, and on hold (#1054)', () => {
  const HELD: SendJobView = {
    ...SCHEDULED,
    schedule: { ...SCHEDULED.schedule!, holdRow: 'tileTest', holdReason: 'The check failed: Base layer tile test. The drone-survey tile server did not answer at zoom 18.', holdAt: '2026-12-10T14:02:00Z' },
  }

  it('shows when it goes, who scheduled it, and that edits go in on their own', async () => {
    showJob(SCHEDULED)
    expect(await screen.findByTestId('scheduled-line')).toHaveTextContent('Fri Dec 11, 18:00 (Central time) · scheduled by BARON. The time moves with the event date.')
    expect(screen.getByText(/Until then your edits go in automatically/)).toBeInTheDocument()
    expect(screen.queryByTestId('hold-banner')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Send now' })).toBeEnabled()
  })

  it('shows the hold with its reason, links to the fix, and turns Send now off', async () => {
    showJob(HELD)
    expect(await screen.findByTestId('hold-banner')).toHaveTextContent('On hold: The check failed: Base layer tile test.')
    expect(screen.getByRole('link', { name: 'Fix it' })).toHaveAttribute('href', '/plans/p1/map')
    expect(screen.getByRole('button', { name: 'Send now' })).toBeDisabled()
    expect(screen.getByTestId('hold-detail')).toHaveTextContent('A required check failed')
  })

  it('offers "Send as me" only for a send that changed hands and is the caller’s', async () => {
    showJob({ ...HELD, schedule: { ...HELD.schedule!, holdRow: 'sender', holdReason: 'The leader changed.' } })
    expect(await screen.findByTestId('confirm-sender')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Fix it' })).not.toBeInTheDocument()
  })

  it('does not offer Send now to a co-leader who is not the sender', async () => {
    showJob({ ...SCHEDULED, mine: false })
    const button = await screen.findByTestId('send-now')
    expect(button).toBeDisabled()
    expect(button).toHaveAttribute('title', 'Only BARON can send this now, because it runs as them.')
  })

  it('changes the time and cancels, through the routes', async () => {
    const spy = showJob(SCHEDULED, {
      'PUT /plan/api/plans/p1/send/schedule': () => json({ ...SCHEDULED, schedule: { ...SCHEDULED.schedule!, dueLabel: 'Fri Dec 11, 15:00', followsDate: false } }),
      'DELETE /plan/api/plans/p1/send/schedule': () => new Response(null, { status: 204 }),
    })
    await userEvent.click(await screen.findByTestId('change-time'))
    await userEvent.type(screen.getByTestId('time-input'), '2026-12-11T15:00')
    await userEvent.click(screen.getByTestId('time-save'))
    expect(await screen.findByTestId('scheduled-line')).toHaveTextContent('Fri Dec 11, 15:00')
    expect(JSON.parse(String((calls(spy, 'PUT', '/send/schedule')[0][1] as RequestInit).body))).toEqual({ when: '2026-12-11T15:00' })

    await userEvent.click(screen.getByTestId('cancel-send'))
    await vi.waitFor(() => expect(calls(spy, 'DELETE', '/send/schedule')).toHaveLength(1))
  })

  it('asks who runs Tracking on this side, shows the default, and saves a change (#1207)', async () => {
    const saved: unknown[] = []
    show(CHECK, { games: [] }, 200, {
      'PUT /plan/api/plans/p1/send/tracking-runners': () => { saved.push('put'); return json({ setting: 'leadersOnly', marked: [] }) },
    })
    const group = await screen.findByRole('radiogroup', { name: 'Who runs BLUFOR Tracking on Raven?' })
    expect(await within(group).findByRole('radio', { name: /At least one per squad/ })).toBeChecked()
    expect(within(group).getByRole('radio', { name: /Every player/ })).not.toBeChecked()
    await userEvent.click(within(group).getByRole('radio', { name: /Leaders only/ }))
    expect(saved).toEqual(['put'])
    expect(await within(group).findByRole('radio', { name: /Leaders only/ })).toBeChecked()
  })

  it('lets a leader mark a tracker on G01, before the send, in squads with none (M1c review M8)', async () => {
    const marked: string[] = []
    const squad = (id: string, name: string, covered: boolean, members: { playerId: string; name: string }[]) =>
      ({ squadId: id, squad: name, platoon: '1st Platoon', covered, trackers: covered ? 1 : 0, leader: null, leaderPlayerId: null,
        members: members.map((m) => ({ ...m, isTracker: false, isLeader: false })) })
    show(CHECK, { games: [] }, 200, {
      'GET /plan/api/plans/p1/send/tracking-runners': () => json({ setting: 'onePerSquad', marked: [], coverage: {
        setting: 'onePerSquad', basis: 'roster', covered: 1, total: 2,
        squads: [squad('s1', '1-1 Viper', true, [{ playerId: 'amy', name: 'Amy Hale' }]), squad('s2', '1-2 Cobra', false, [{ playerId: 'kai', name: 'Kai Lund' }])],
      } }),
      'PUT /plan/api/plans/p1/send/trackers/kai': () => { marked.push('kai'); return json({ setting: 'onePerSquad', marked: [], coverage: null }) },
    })
    await userEvent.selectOptions(await screen.findByLabelText('Mark a tracker in 1-2 Cobra'), 'kai')
    await userEvent.click(screen.getByRole('button', { name: 'Mark' }))
    await vi.waitFor(() => expect(marked).toEqual(['kai']))
    // Control: a squad that has a tracker offers no control.
    expect(screen.queryByLabelText('Mark a tracker in 1-1 Viper')).toBeNull()
  })
})

describe('G04: a stopped update uses update words and has a way out (#1290)', () => {
  const UPDATE: SendJobView = { ...JOB, kind: 'update', canDrop: true, steps: JOB.steps.slice(0, 4) }

  it('does not say players have not been told, and counts the parts that are in', async () => {
    showJob(UPDATE)
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('3 of 4 parts are in. The rest is not sent.')
    expect(screen.getByTestId('send-sub')).toHaveTextContent('Retry, or leave it.')
    expect(screen.getByTestId('send-card')).not.toHaveTextContent('Players have not')
    expect(screen.getByTestId('send-card')).not.toHaveTextContent('first order go out')
  })

  it('keeps the first-send words for a first send (control)', async () => {
    showJob(JOB)
    expect(await screen.findByTestId('send-heading')).toHaveTextContent('Players have not been told yet.')
    expect(screen.queryByTestId('drop-update')).not.toBeInTheDocument()
  })

  it('drops the update and shows no job', async () => {
    const spy = showJob(UPDATE, { 'DELETE /plan/api/plans/p1/send/update': () => new Response(null, { status: 204 }) })
    await userEvent.click(await screen.findByRole('button', { name: 'Drop this update' }))
    await waitFor(() => expect(spy.mock.calls.some(([u, init]) => String(u).endsWith('/send/update') && init?.method === 'DELETE')).toBe(true))
    await waitFor(() => expect(screen.queryByTestId('send-card')).not.toBeInTheDocument())
  })

  it('offers no drop to someone who may not drop it', async () => {
    showJob({ ...UPDATE, mine: false, canRetry: false, canDrop: false })
    await screen.findByTestId('send-heading')
    expect(screen.queryByRole('button', { name: 'Drop this update' })).not.toBeInTheDocument()
  })
})
