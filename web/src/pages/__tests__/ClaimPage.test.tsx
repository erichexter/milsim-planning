import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

/** The page behind a personal claim link (#1228, review M3). */
const ROUTE = '/claim/tokXYZ'

beforeEach(() => {
  vi.restoreAllMocks()
  localStorage.clear()
  sessionStorage.clear()
})

function mount(opts: { signedIn?: boolean; confirmed?: boolean; claim?: () => Response } = {}) {
  const { signedIn = true, confirmed = true, claim } = opts
  if (signedIn) saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  const claimed: string[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: confirmed }),
      'POST /plan/api/claims/tokXYZ': () => {
        claimed.push('tokXYZ')
        return claim ? claim() : json({ factionPlanId: 'p9', alreadyOnPlan: false, needsApproval: false })
      },
      'GET /plan/api/plans': () => json({ lead: [], playIn: [], helpPlan: [] }),
    }),
  )
  renderAt(ROUTE)
  return claimed
}

describe('the claim page', () => {
  it('takes the place when a confirmed account presses the button', async () => {
    const claimed = mount()
    await userEvent.click(await screen.findByRole('button', { name: 'Take my place' }))
    expect(await screen.findByTestId('claim-done')).toHaveTextContent('Your place is yours')
    expect(claimed).toEqual(['tokXYZ'])
    expect(screen.getByRole('link', { name: 'Open the side' })).toHaveAttribute('href', expect.stringContaining('/plans/p9'))
  })

  it('sends a signed-out visitor to sign in and back to this link, and offers no button press', async () => {
    const claimed = mount({ signedIn: false })
    const link = await screen.findByRole('link', { name: /Sign in or make an account/ })
    expect(link.getAttribute('href')).toContain('next=%2Fclaim%2FtokXYZ')
    expect(screen.getByRole('button', { name: 'Take my place' })).toBeDisabled()
    expect(claimed).toEqual([])
  })

  it('asks an unconfirmed account to confirm first and does not call the server', async () => {
    const claimed = mount({ confirmed: false })
    expect(await screen.findByText(/Confirm your email first/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Take my place' })).toBeDisabled()
    expect(claimed).toEqual([])
  })

  it('says a dead link does not work and asks for a new one', async () => {
    mount({
      claim: () => json({ error: 'That link does not work any more.', reason: 'claimUnavailable' }, 404),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Take my place' }))
    expect(await screen.findByText(/Ask your leader for a new one/)).toBeInTheDocument()
    expect(screen.queryByTestId('claim-done')).not.toBeInTheDocument()
  })

  it('says so when the person is on the side already', async () => {
    mount({ claim: () => json({ factionPlanId: 'p9', alreadyOnPlan: true, needsApproval: false }) })
    await userEvent.click(await screen.findByRole('button', { name: 'Take my place' }))
    expect(await screen.findByTestId('claim-done')).toHaveTextContent('already')
  })
})
