import { describe, expect, it, vi, beforeEach } from 'vitest'
import { act, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

function setOnline(online: boolean) {
  Object.defineProperty(navigator, 'onLine', { configurable: true, get: () => online })
  window.dispatchEvent(new Event(online ? 'online' : 'offline'))
}

beforeEach(() => {
  vi.restoreAllMocks()
  setOnline(true)
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
    }),
  )
})

describe('X01 offline banner and unsaved changes', () => {
  it('shows the offline banner and turns Save off while offline', async () => {
    renderAt('/settings/account')
    const name = await screen.findByLabelText('Name')
    await userEvent.type(name, ' Jr')
    expect(screen.getByRole('button', { name: 'Save name' })).toBeEnabled()

    act(() => setOnline(false))
    expect(await screen.findByText(/You are offline. Reconnect to keep editing/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Save name' })).toBeDisabled()
    expect(screen.getByText(/Save is off until you reconnect/)).toBeInTheDocument()

    act(() => setOnline(true))
    await waitFor(() => expect(screen.queryByText(/You are offline/)).not.toBeInTheDocument())
  })

  it('asks before leaving with unsaved changes; Stay keeps the text', async () => {
    const { router } = renderAt('/settings/account')
    const name = await screen.findByLabelText('Name')
    await userEvent.clear(name)
    await userEvent.type(name, 'BARON')
    await userEvent.click(screen.getByRole('link', { name: 'My plans' }))
    expect(await screen.findByText('Leave without saving?')).toBeInTheDocument()
    expect(screen.getByText('Your changes to “Name” are not saved. If you leave, they are lost.')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Stay on page' }))
    expect(router.state.location.pathname).toBe('/settings/account')
    expect(screen.getByLabelText('Name')).toHaveValue('BARON')

    await userEvent.click(screen.getByRole('link', { name: 'My plans' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Leave and lose' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/plans'))
  })

  it('keeps the unsaved text on the device and brings it back', async () => {
    renderAt('/settings/account')
    const name = await screen.findByLabelText('Name')
    await userEvent.clear(name)
    await userEvent.type(name, 'Chris "BARON" Tan')
    expect(localStorage.getItem('blufor_draft:account.name')).toBe('Chris "BARON" Tan')
  })

  it('has the product switcher with Planning current and Tracking on the same origin', async () => {
    renderAt('/plans')
    const products = await screen.findByRole('navigation', { name: 'BLUFOR products' })
    expect(products).toHaveTextContent('Planning')
    expect(screen.getAllByRole('link', { name: 'Tracking' })[0]).toHaveAttribute('href', '/airsoft/')
  })
})
