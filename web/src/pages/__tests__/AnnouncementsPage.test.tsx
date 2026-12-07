import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const API = '/plan/api/plans/p1/announcements'

const COMPOSE = {
  sideName: 'Task Force Raven',
  shortName: 'Raven',
  audiences: [
    { key: 'everyone', label: 'Everyone on Raven', emailCount: 157 },
    { key: 'leaders', label: 'Leaders only', emailCount: 16 },
    { key: 'coLeaders', label: 'Co-leaders', emailCount: 2 },
    { key: 'notInSquad', label: 'Not in a squad yet', emailCount: 26 },
  ],
  noAccountYet: 7,
  factsDraft: null as null | { subject: string; body: string; changedAt: string },
}

const SENT = [
  {
    id: 'b1', subject: 'Comms published', body: 'See the briefing.', sentAt: '2026-12-03T18:00:00Z', recipientCount: 157,
    audience: 'everyone', delivered: 154, failed: 3, sending: false,
  },
  {
    id: 'b2', subject: 'Leaders call Sunday 20:00', body: 'Call.', sentAt: '2026-11-18T18:00:00Z', recipientCount: 16,
    audience: 'leaders', delivered: 16, failed: 0, sending: false,
  },
]

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (compose = COMPOSE, sent: object[] = SENT, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [`GET ${API}/compose`]: () => json(compose),
      [`GET ${API}`]: () => json(sent),
      ...extra,
    }),
  )
  renderAt('/plans/p1/announcements')
}

describe('CM1: Announcements (#1034)', () => {
  it('shows the empty state from the board when nothing was sent', async () => {
    mount(COMPOSE, [])
    const empty = await screen.findByTestId('nothing-sent')
    expect(within(empty).getByRole('heading', { name: 'Nothing sent yet' })).toBeInTheDocument()
    expect(
      within(empty).getByText('Write it once: copy it for your Facebook group or group text, and Planning emails it too.'),
    ).toBeInTheDocument()
    await userEvent.click(within(empty).getByRole('button', { name: 'Write one' }))
    expect(screen.getByLabelText('Subject')).toHaveFocus()
  })

  it('draws every audience chip whole and says how many each one emails', async () => {
    mount()
    const chips = await screen.findByTestId('audiences')
    const buttons = within(chips).getAllByRole('button')
    expect(buttons).toHaveLength(4)
    // Not clipped: each chip keeps its label on one line and the row wraps instead.
    for (const b of buttons) expect(b.className).toContain('whitespace-nowrap')
    expect(chips.className).toContain('flex-wrap')

    expect(screen.getByTestId('audience-count')).toHaveTextContent('email to 157 Raven players')
    expect(screen.getByTestId('audience-count')).toHaveTextContent('7 on Raven have no BLUFOR account yet')
    await userEvent.click(within(chips).getByRole('button', { name: 'Leaders only' }))
    expect(screen.getByTestId('audience-count')).toHaveTextContent('email to 16 people')
  })

  it('sends to the chosen audience', async () => {
    let sent: unknown = null
    mount(COMPOSE, SENT, {
      [`POST ${API}`]: (init) => {
        sent = JSON.parse(String(init?.body))
        return json({ blastId: 'b3', recipientCount: 2 }, 202)
      },
    })
    await userEvent.click(within(await screen.findByTestId('audiences')).getByRole('button', { name: 'Co-leaders' }))
    await userEvent.type(screen.getByLabelText('Subject'), 'Leaders call')
    await userEvent.type(screen.getByLabelText('Message'), 'Sunday 20:00.')
    await userEvent.click(screen.getByRole('button', { name: /Also email 2 people/ }))
    expect(await screen.findByText('Sent to 2 people.')).toBeInTheDocument()
    expect(sent).toEqual({ subject: 'Leaders call', body: 'Sunday 20:00.', audience: 'coLeaders' })
  })

  it('offers the draft after the event dates moved, marked as such', async () => {
    mount({
      ...COMPOSE,
      factsDraft: { subject: 'The event times changed', body: 'The event moved.\nWas: Sat Dec 12\nNow: Sat Dec 19', changedAt: '2026-12-06T00:00:00Z' },
    })
    expect(await screen.findByDisplayValue('The event times changed')).toBeInTheDocument()
    expect(screen.getByLabelText('Message')).toHaveValue('The event moved.\nWas: Sat Dec 12\nNow: Sat Dec 19')
    expect(screen.getByText('From an event facts change')).toBeInTheDocument()
  })

  it('lists what was sent with its delivery results, and who failed on request', async () => {
    mount(COMPOSE, SENT, {
      [`GET ${API}/b1/deliveries`]: () =>
        json([
          { address: 'bad@example.com', status: 'failed', error: 'validation_error', at: '2026-12-03T18:00:00Z' },
          { address: 'ok@example.com', status: 'sent', error: null, at: '2026-12-03T18:00:00Z' },
        ]),
    })
    const rows = await screen.findByTestId('sent-rows')
    expect(within(rows).getAllByRole('listitem')).toHaveLength(2)
    expect(within(rows).getByText('154 delivered · 3 failed')).toBeInTheDocument()
    expect(within(rows).getByText('16 delivered')).toBeInTheDocument()
    expect(within(rows).getByText(/Leaders only/)).toBeInTheDocument()

    await userEvent.click(within(rows).getByRole('button', { name: 'See the 3 failed' }))
    const who = await screen.findByTestId('deliveries-b1')
    expect(within(who).getByText('bad@example.com')).toBeInTheDocument()
    expect(within(who).getByText('(validation_error)')).toBeInTheDocument()
  })
})
