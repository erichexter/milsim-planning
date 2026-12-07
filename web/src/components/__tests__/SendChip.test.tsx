import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

/** G04 draws "SENDING STOPPED" under the side's name, so a leader sees it from every page (#1052). */
describe('the send state under the side name', () => {
  const open = (sendState: 'sending' | 'stopped' | null) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT) }))
    renderAt('/plans/p1', { overview: { ...DEFAULT_OVERVIEW, sendState } })
  }

  it('says the send stopped, instead of the status', async () => {
    open('stopped')
    const nav = (await screen.findAllByText('Sending stopped'))[0]
    expect(nav).toBeInTheDocument()
  })

  it('says a send is going', async () => {
    open('sending')
    expect((await screen.findAllByText('Sending'))[0]).toBeInTheDocument()
  })

  it('says the status when no send is live (the control)', async () => {
    open(null)
    expect((await screen.findAllByText('Recruiting'))[0]).toBeInTheDocument()
    expect(screen.queryByText('Sending stopped')).not.toBeInTheDocument()
    void within
  })
})
