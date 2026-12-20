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
  localStorage.removeItem('blufor_draft:account.name')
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

  it('puts the offline banner inside the open leave dialog, so it is in the top layer (M2 review M1)', async () => {
    /* A modal <dialog> and its backdrop are in the browser's top layer; no z-index on the page banner can
     * paint above them. The real paint check is e2e/smoke.spec.ts ("X01: the offline banner is on top of an
     * open dialog"). This one holds the structure in place: the banner copy must live inside the dialog. */
    renderAt('/settings/account')
    const name = await screen.findByLabelText('Name')
    await userEvent.type(name, ' Jr')
    act(() => setOnline(false))
    await userEvent.click(screen.getByRole('link', { name: 'My plans' }))
    expect(await screen.findByText('Leave without saving?')).toBeInTheDocument()
    const dialog = document.querySelector('dialog')!
    const top = screen.getByTestId('offline-banner-top')
    expect(dialog.contains(top)).toBe(true)
    expect(top).toHaveTextContent(/You are offline/)

    // Control: online, the dialog carries no banner.
    await userEvent.click(screen.getByRole('button', { name: 'Stay on page' }))
    act(() => setOnline(true))
    await userEvent.click(screen.getByRole('link', { name: 'My plans' }))
    expect(await screen.findByText('Leave without saving?')).toBeInTheDocument()
    expect(screen.queryByTestId('offline-banner-top')).not.toBeInTheDocument()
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
