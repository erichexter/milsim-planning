import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const EVENT_DRAFT = {
  eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-12-12',
  startsAtTime: '09:00',
  endsOn: '2099-12-13',
  endsAtTime: '13:00',
  gateOpensAtTime: '06:30',
  timeZone: 'America/Chicago',
  fieldName: 'Kestrel Ranch, Dripping Springs, TX',
  eventSiteUrl: '',
}

beforeEach(() => {
  vi.restoreAllMocks()
  try { window.localStorage.clear() } catch { /* a private window has none */ }
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  window.localStorage.setItem('blufor_draft:plan-new', JSON.stringify(EVENT_DRAFT))
})

let sent: Record<string, unknown> | null = null

const mount = (extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  sent = null
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      'POST /plan/api/plans': (init) => {
        sent = JSON.parse(String(init?.body)) as Record<string, unknown>
        return json({ id: 'p1' }, 201)
      },
      ...extra,
    }),
  )
  renderAt('/plans/new/side')
}

describe('C02: Plan my side, step 2 (#994)', () => {
  it('shows the event from step 1 and says the draft is saved', async () => {
    mount()
    expect(await screen.findByText(/OP: KESTREL RIDGE/)).toBeInTheDocument()
    expect(screen.getByText(/draft saved/)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Your side (BLUFOR)' })).toBeInTheDocument()
  })

  it('sends step 1 and step 2 together, because step 1 could not create the plan', async () => {
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.type(screen.getByLabelText(/^Short name/), 'Raven')
    await userEvent.type(screen.getByLabelText(/^Cap/), '200')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))

    await vi.waitFor(() => expect(sent).not.toBeNull())
    expect(sent).toMatchObject({
      eventName: 'OP: KESTREL RIDGE',
      fieldName: 'Kestrel Ranch, Dripping Springs, TX',
      timeZone: 'America/Chicago',
      gateOpensAtTime: '06:30:00',
      sideName: 'Task Force Raven',
      shortName: 'Raven',
      cap: 200,
    })
  })

  it('will not go on without a side name', async () => {
    mount()
    await userEvent.click(await screen.findByRole('button', { name: 'Next: your people' }))
    expect(await screen.findByText('Name your side.')).toBeInTheDocument()
    expect(sent).toBeNull()
  })

  it('calls the other side OPFOR, and marks that whole card optional', async () => {
    mount()
    const card = await screen.findByTestId('opfor-card')
    expect(within(card).getByRole('heading', { name: 'OPFOR' })).toBeInTheDocument()
    // "Optional" is also the Cap hint, so this is scoped to the OPFOR card.
    expect(within(card).getByText('Optional')).toBeInTheDocument()
    expect(screen.getByText(/OPFOR never sees your plan/)).toBeInTheDocument()
    expect(screen.getByText('For your briefing only')).toBeInTheDocument()
  })

  it('finishes with nothing filled in about OPFOR', async () => {
    // The card is optional, so a leader who knows nothing about them still gets a plan.
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))

    await vi.waitFor(() => expect(sent).not.toBeNull())
    expect(sent).toMatchObject({ opforName: 'OPFOR', opforSize: null, opforLeaderEmail: null })
  })

  it('hides the email field until the box is ticked', async () => {
    mount()
    await screen.findByRole('heading', { name: 'OPFOR' })

    expect(screen.queryByLabelText(/leader's email/i)).not.toBeInTheDocument()
    expect(screen.getByText('Ticking shows an email field.')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('checkbox', { name: /Invite the OPFOR leader/ }))
    expect(await screen.findByLabelText(/leader's email/i)).toBeInTheDocument()
  })

  it('does not send an address the leader then unticked', async () => {
    /* Unticking is a decision. Keeping the address anyway would send an invitation they just
     * decided against. */
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    const box = screen.getByRole('checkbox', { name: /Invite the OPFOR leader/ })
    await userEvent.click(box)
    await userEvent.type(await screen.findByLabelText(/leader's email/i), 'their.leader@example.com')
    await userEvent.click(box)

    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))
    await vi.waitFor(() => expect(sent).not.toBeNull())
    expect(sent).toMatchObject({ opforLeaderEmail: null })
  })

  it('never blocks on the OPFOR leader address', async () => {
    // The board's tick is soft. A half-typed address must not cost them the plan.
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.click(screen.getByRole('checkbox', { name: /Invite the OPFOR leader/ }))
    await userEvent.type(await screen.findByLabelText(/leader's email/i), 'half-typed')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))

    await vi.waitFor(() => expect(sent).not.toBeNull())
  })

  it('splits co-leader addresses however they were typed', async () => {
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.type(screen.getByLabelText(/^Co-leaders/), 'jo.park@example.com, sam@example.com')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))

    await vi.waitFor(() => expect(sent).not.toBeNull())
    expect(sent).toMatchObject({ coLeaderEmails: ['jo.park@example.com', 'sam@example.com'] })
  })

  it('refuses a co-leader address that is not one, and names it', async () => {
    mount()
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.type(screen.getByLabelText(/^Co-leaders/), 'not-an-address')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))

    expect(await screen.findByText(/not-an-address does not look like an email address/)).toBeInTheDocument()
    expect(sent).toBeNull()
  })

  it('sends people back to step 1 when there is no event draft', async () => {
    window.localStorage.removeItem('blufor_draft:plan-new')
    mount()
    expect(await screen.findByText(/Start with the event first/)).toBeInTheDocument()
  })
})
