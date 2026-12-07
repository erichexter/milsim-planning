import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const BILLING = { sidesPlanned: 6, largestSidePlayers: 164, largestSideName: 'Task Force Raven', filesStoredBytes: 1_200_000_000 }

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (billing: object) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/account/billing': () => json(billing),
    }),
  )
  renderAt('/settings/billing')
}

describe('Settings, Plan and billing (S02, #1012)', () => {
  it('shows only free during beta, no price and no card', async () => {
    mount(BILLING)
    expect(await screen.findByText('Free during beta')).toBeInTheDocument()
    expect(screen.getByText('BLUFOR Planning is in beta.')).toBeInTheDocument()
    expect(screen.getByText('No card on file.')).toBeInTheDocument()
    // Q9: no pricing tiers, and no leftover copy from the old billing screen.
    expect(screen.queryByText(/events organized/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/\$/)).not.toBeInTheDocument()
  })

  it('shows the real year-to-date tiles', async () => {
    mount(BILLING)
    expect(within(await screen.findByTestId('stat-sides-planned')).getByText('6')).toBeInTheDocument()

    const largest = screen.getByTestId('stat-largest-side')
    expect(within(largest).getByText('164 players')).toBeInTheDocument()
    expect(within(largest).getByText('Task Force Raven')).toBeInTheDocument()

    expect(within(screen.getByTestId('stat-files-stored')).getByText('1.2 GB')).toBeInTheDocument()
  })

  it('shows zeroes, not sample numbers, for a person with no sides', async () => {
    mount({ sidesPlanned: 0, largestSidePlayers: 0, largestSideName: null, filesStoredBytes: 0 })
    expect(within(await screen.findByTestId('stat-sides-planned')).getByText('0')).toBeInTheDocument()
    const largest = screen.getByTestId('stat-largest-side')
    expect(within(largest).getByText('—')).toBeInTheDocument()
    expect(within(largest).getByText('No sides yet')).toBeInTheDocument()
  })
})
