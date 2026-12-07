import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const OWNED = {
  ownedPlans: [
    { planId: 'p1', side: 'Raven', eventName: 'OP: KESTREL RIDGE', isDraft: false, goesTo: 'ATLAS (Jo Park)' },
    { planId: 'p2', side: 'Raven', eventName: 'OP: COLD STEEL', isDraft: true, goesTo: null },
  ],
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (preview: object, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/account/deletion': () => json(preview),
      ...extra,
    }),
  )
  renderAt('/settings/account')
}

describe('Settings, delete account (S01, #1012)', () => {
  it('says what happens to each owned side before the person deletes', async () => {
    mount(OWNED)

    // Wait for the preview to load, then read the card.
    await screen.findByText('To keep a plan, add a co-leader first.')
    const card = screen.getByTestId('delete-account')
    expect(within(card).getByText('Delete account')).toBeInTheDocument()
    expect(within(card).getByText('Deletes your account in Planning and Tracking. What happens to what you own:')).toBeInTheDocument()

    // A side with a co-leader is handed on.
    expect(within(card).getByText("Raven's plan for OP: KESTREL RIDGE (Planning)")).toBeInTheDocument()
    expect(within(card).getByText('Goes to ATLAS (Jo Park), co-leader')).toBeInTheDocument()

    // A side with none is deleted, and a draft says so.
    expect(within(card).getByText("Raven's plan for OP: COLD STEEL (draft)")).toBeInTheDocument()
    expect(within(card).getByText('No co-leader: deleted')).toBeInTheDocument()

    expect(within(card).getByText('To keep a plan, add a co-leader first.')).toBeInTheDocument()
  })

  it('asks before it deletes, then deletes the account', async () => {
    let deleted = false
    mount(OWNED, {
      'DELETE /plan/api/account': () => {
        deleted = true
        return new Response(null, { status: 204 })
      },
    })

    // The button is live only once the preview has loaded.
    await screen.findByText('To keep a plan, add a co-leader first.')
    await userEvent.click(screen.getByRole('button', { name: 'Delete account…' }))
    expect(deleted).toBe(false)
    expect(screen.getByText('Delete your account for good? This cannot be undone.')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Yes, delete my account' }))
    await vi.waitFor(() => expect(deleted).toBe(true))
  })

  it('tells a person with no sides that nothing is handed on', async () => {
    mount({ ownedPlans: [] })
    expect(await screen.findByText('You do not lead any sides. Nothing is handed on.')).toBeInTheDocument()
  })
})
