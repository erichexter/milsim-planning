import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const VIEW = {
  side: 'Raven', eventName: 'OP: KESTREL RIDGE', state: 'inTracking', players: 164, emails: 160,
  canWithdraw: true, isOwner: true, canDelete: false,
  deleteBlockedReason: 'This side was sent to Tracking. Withdraw it instead.',
  subject: 'Raven is withdrawn from OP: KESTREL RIDGE',
  message: 'Raven is withdrawn from OP: KESTREL RIDGE. The game in BLUFOR Tracking has ended.',
}
const RESULT = { gameEnded: true, orderPosted: true, linkClosed: true, emailed: 160, emailProblem: null, tokensQueued: 1 }
const GET = 'GET /plan/api/plans/p1/withdraw'
const POST = 'POST /plan/api/plans/p1/withdraw'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (view: object = VIEW, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [GET]: () => json(view), ...extra }),
  )
  renderAt('/plans/p1/settings/danger')
  return spy
}

describe('S04: Faction settings, Danger zone (#1068)', () => {
  it('says what withdrawing does, in the board words', async () => {
    mount()
    const card = await screen.findByTestId('withdraw-card')
    expect(within(card).getByText('Withdraw Raven from OP: KESTREL RIDGE')).toBeInTheDocument()
    expect(within(card).getByText(/Ends Raven.s game in Tracking\. This cannot be undone; nothing is deleted/)).toBeInTheDocument()
    expect(within(card).getByText(/Emails Raven.s 164 players and co-leaders/)).toBeInTheDocument()
    expect(within(card).getByText(/Tickets are not refunded here/)).toBeInTheDocument()
    // The opposing side is never named with an internal label.
    expect(document.body.textContent).not.toMatch(/path A|M1d|FactionPlan/)
  })

  it('keeps the button off until the side name is typed, and sends the name', async () => {
    const spy = mount(VIEW, { [POST]: () => json(RESULT), 'GET /plan/api/plans/p1/withdraw': () => json(VIEW) })
    await userEvent.click(await screen.findByRole('button', { name: /withdraw raven/i }))

    const dialog = await screen.findByTestId('danger-dialog')
    expect(within(dialog).getByText(/This cannot be undone/)).toBeInTheDocument()
    const go = within(dialog).getAllByRole('button', { name: /withdraw raven/i }).at(-1)!
    expect(go).toBeDisabled()

    await userEvent.type(within(dialog).getByLabelText('Side name'), 'Falcon')
    expect(go).toBeDisabled()
    await userEvent.clear(within(dialog).getByLabelText('Side name'))
    await userEvent.type(within(dialog).getByLabelText('Side name'), 'raven')
    expect(go).toBeEnabled()

    await userEvent.click(go)
    await waitFor(() => expect(screen.queryByTestId('danger-dialog')).not.toBeInTheDocument())
    const post = spy.mock.calls.find(([u, i]) => String(u).endsWith('/withdraw') && i?.method === 'POST')!
    expect(JSON.parse(String(post[1]!.body))).toMatchObject({ confirmName: 'raven', emailPlayers: true })
  })

  it('shows the refusal in the dialog and keeps it open', async () => {
    mount(VIEW, { [POST]: () => json({ error: 'BLUFOR Tracking does not let you end this game.', reason: 'notGameLeader' }, 403) })
    await userEvent.click(await screen.findByRole('button', { name: /withdraw raven/i }))
    const dialog = await screen.findByTestId('danger-dialog')
    await userEvent.type(within(dialog).getByLabelText('Side name'), 'Raven')
    await userEvent.click(within(dialog).getAllByRole('button', { name: /withdraw raven/i }).at(-1)!)
    expect(await within(dialog).findByText(/does not let you end this game/)).toBeInTheDocument()
  })

  it('turns delete off, with the reason, for a side that is in Tracking', async () => {
    mount({ ...VIEW, deleteBlockedReason: 'This side is in BLUFOR Tracking. Withdraw it first, then delete the plan.' })
    const card = await screen.findByTestId('delete-card')
    expect(within(card).getByRole('button', { name: /delete plan/i })).toBeDisabled()
    expect(within(card).getByTestId('delete-reason')).toHaveTextContent('Withdraw it first')
  })

  it('offers delete for a plan with players, says what goes, and sends the typed name', async () => {
    const spy = mount(
      { ...VIEW, state: 'notSent', canWithdraw: false, canDelete: true, deleteBlockedReason: null, players: 164 },
      { 'DELETE /plan/api/plans/p1?confirmName=raven': () => new Response(null, { status: 204 }), 'GET /plan/api/plans': () => json([]) },
    )
    const card = await screen.findByTestId('delete-card')
    expect(within(card).getByTestId('delete-reason')).toHaveTextContent(/164 players.*roster.*uploaded files.*14 days/)
    await userEvent.click(within(card).getByRole('button', { name: /delete plan/i }))
    const dialog = await screen.findByTestId('danger-dialog')
    const go = within(dialog).getAllByRole('button', { name: /delete plan/i }).at(-1)!
    expect(go).toBeDisabled()
    await userEvent.type(within(dialog).getByLabelText('Side name'), 'raven')
    await userEvent.click(go)
    const call = spy.mock.calls.find(([, i]) => i?.method === 'DELETE')!
    expect(String(call[0])).toContain('/plans/')
    expect(String(call[0])).toContain('?confirmName=raven')
  })

  it('offers delete for an empty plan, and nothing to withdraw', async () => {
    mount({ ...VIEW, state: 'notSent', canWithdraw: false, canDelete: true, deleteBlockedReason: null })
    const card = await screen.findByTestId('delete-card')
    expect(within(card).getByRole('button', { name: /delete plan/i })).toBeEnabled()
    expect(screen.queryByRole('button', { name: /withdraw raven/i })).not.toBeInTheDocument()
  })

  it('says the side is withdrawn once the game has ended', async () => {
    mount({ ...VIEW, state: 'ended', canWithdraw: false })
    expect(await screen.findByText(/Raven is withdrawn\. Its game in BLUFOR Tracking has ended/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /withdraw raven/i })).not.toBeInTheDocument()
  })

  it('shows the retention date, and Keep in the last month posts to keep (#1128)', async () => {
    const soon = new Date(Date.now() + 10 * 24 * 60 * 60 * 1000).toISOString()
    const later = new Date(Date.now() + 365 * 24 * 60 * 60 * 1000).toISOString()
    const spy = mount({ ...VIEW, deletesAt: soon, keepOffered: true }, { 'POST /plan/api/plans/p1/keep': () => json({ deletesAt: later }) })
    const box = await screen.findByTestId('retention')
    expect(box).toHaveTextContent('12 months after its end date')
    await userEvent.click(within(box).getByRole('button', { name: /keep for 12 more months/i }))
    await waitFor(() => expect(spy.mock.calls.some(([u, i]) => String(u).endsWith('/plans/p1/keep') && i?.method === 'POST')).toBe(true))
  })

  it('hides Keep from a co-leader', async () => {
    const soon = new Date(Date.now() + 10 * 24 * 60 * 60 * 1000).toISOString()
    mount({ ...VIEW, isOwner: false, deletesAt: soon, keepOffered: true })
    const box = await screen.findByTestId('retention')
    expect(within(box).queryByRole('button', { name: /keep/i })).not.toBeInTheDocument()
    expect(box).toHaveTextContent('Only the faction leader can keep it')
  })

  it('shows no Keep long before the date', async () => {
    const far = new Date(Date.now() + 200 * 24 * 60 * 60 * 1000).toISOString()
    mount({ ...VIEW, deletesAt: far, keepOffered: false })
    const box = await screen.findByTestId('retention')
    expect(within(box).queryByRole('button', { name: /keep/i })).not.toBeInTheDocument()
  })

  it('shows no retention line for a plan with no dates', async () => {
    mount({ ...VIEW, deletesAt: null })
    await screen.findByTestId('delete-card')
    expect(screen.queryByTestId('retention')).not.toBeInTheDocument()
  })
})

