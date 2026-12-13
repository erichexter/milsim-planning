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
    expect(within(card).getByText('Delete Planning account')).toBeInTheDocument()
    expect(within(card).getByText('This deletes your BLUFOR Planning account and your Planning data only.')).toBeInTheDocument()
    expect(within(card).getByText('Each plan goes to its first co-leader (the one added first). A plan with no co-leader is deleted.')).toBeInTheDocument()

    // A side with a co-leader is handed on.
    expect(within(card).getByText("Raven's plan for OP: KESTREL RIDGE (Planning)")).toBeInTheDocument()
    expect(within(card).getByText('Goes to ATLAS (Jo Park), co-leader')).toBeInTheDocument()

    // A side with none is deleted, and a draft says so.
    expect(within(card).getByText("Raven's plan for OP: COLD STEEL (draft)")).toBeInTheDocument()
    expect(within(card).getByText('No co-leader: deleted')).toBeInTheDocument()

    expect(within(card).getByText('To keep a plan, add a co-leader first.')).toBeInTheDocument()
  })

  /* #1380: the card said "Deletes your account in Planning and Tracking". DELETE /account runs
   * AccountDeletionService.EraseAsync, which never calls Tracking. These pin the true text. */
  it('says it deletes Planning only, and how to delete the BLUFOR app account', async () => {
    mount(OWNED)
    await screen.findByText('To keep a plan, add a co-leader first.')
    const card = screen.getByTestId('delete-account')

    // Nothing on the page may claim the delete reaches Tracking.
    expect(document.body.textContent).not.toMatch(/Planning and Tracking\. What happens/)
    expect(document.body.textContent).not.toMatch(/Changes here apply to both/)
    expect(card.textContent).not.toMatch(/Tracking/)
    expect(screen.getByText('One BLUFOR sign-in for Planning and Tracking. Your name and the delete below apply to Planning only.')).toBeInTheDocument()

    // What EraseAsync does to everything else, one line each.
    const also = within(card).getByTestId('delete-account-also')
    expect(within(also).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      'If you co-lead another leader’s plan, you stop being a co-leader there.',
      'On other leaders’ rosters, your name stays as the leader typed it. Your email and your account link are removed.',
      'A field you own goes to its first staff member. A field with no other staff is deleted, but its events stay.',
      'Your AI-assistant tokens and records are removed.',
      'Your BLUFOR email and password still sign you in. If you sign in to Planning again, you get a new, empty Planning account.',
    ])

    // The BLUFOR app path, from the app itself (airsoft-app Home/AccountSheet.swift, ui/home/AccountScreens.kt).
    const blufor = within(card).getByTestId('delete-account-blufor')
    expect(blufor.textContent?.replace(/\s+/g, ' ')).toBe(
      'This does not delete your BLUFOR app account. To delete it, open the BLUFOR app, tap your initials at the top of the Games screen, ' +
        'then tap Delete account. Without the app, use hexception.com/apps/blufor/delete-account.',
    )
    expect(within(blufor).getByRole('link', { name: 'hexception.com/apps/blufor/delete-account' })).toHaveAttribute(
      'href',
      'https://hexception.com/apps/blufor/delete-account',
    )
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
    await userEvent.click(screen.getByRole('button', { name: 'Delete Planning account…' }))
    expect(deleted).toBe(false)
    expect(screen.getByText('Delete your Planning account for good? This cannot be undone. Your BLUFOR app account stays.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Keep my Planning account' })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Yes, delete my Planning account' }))
    await vi.waitFor(() => expect(deleted).toBe(true))
  })

  it('tells a person with no sides that nothing is handed on', async () => {
    mount({ ownedPlans: [] })
    expect(await screen.findByText('You do not lead any sides. Nothing is handed on.')).toBeInTheDocument()
  })
})
