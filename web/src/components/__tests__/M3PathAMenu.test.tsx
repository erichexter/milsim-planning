import { beforeEach, describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { SignedInHeader } from '../AppShell'

vi.mock('@/hooks/useAccount', () => ({
  useAccount: () => ({ data: { displayName: 'Pat Player', email: 'pat@example.com' } }),
}))

const getMock = vi.fn()
vi.mock('@/lib/api', async (orig) => ({ ...(await orig<typeof import('@/lib/api')>()), get: (...a: unknown[]) => getMock(...a) }))

/**
 * M3 REVIEW, finding M3 (#1095): BUILD-PLAN 6.7 says path B "changes no path A screen". This is the account
 * menu that every signed-in person sees, a path A faction leader or a plain player included. #1333 added
 * "Your fields" to it with no condition. It now shows only to a person who is on some field's staff.
 */
async function openMenu() {
  const router = createMemoryRouter([{ path: '*', element: <SignedInHeader /> }], { initialEntries: ['/plans'] })
  render(<QueryClientProvider client={new QueryClient()}><RouterProvider router={router} /></QueryClientProvider>)
  await userEvent.click(screen.getByRole('button', { name: 'Account menu' }))
  expect(screen.getByRole('menuitem', { name: /Account settings/ })).toBeInTheDocument() // control: the menu is open
}

describe('the account menu and "Your fields"', () => {
  beforeEach(() => getMock.mockReset())

  it('is absent for a plain player with no field (SHADE)', async () => {
    getMock.mockResolvedValue([])
    await openMenu()
    await vi.waitFor(() => expect(getMock).toHaveBeenCalledWith('/fields'))
    expect(screen.queryByRole('menuitem', { name: /Your fields/ })).toBeNull()
  })

  it('is absent when the read of the fields fails', async () => {
    getMock.mockImplementation((p: string) => (p === '/fields' ? Promise.reject(new Error('403')) : Promise.resolve([])))
    await openMenu()
    await vi.waitFor(() => expect(getMock).toHaveBeenCalled())
    expect(screen.queryByRole('menuitem', { name: /Your fields/ })).toBeNull()
  })

  it('is present for a person on a field staff', async () => {
    getMock.mockResolvedValue([{ id: 'f1', name: 'Cedar Hill Airsoft', role: 'Owner' }])
    await openMenu()
    expect(await screen.findByRole('menuitem', { name: /Your fields/ })).toBeInTheDocument()
  })
})
