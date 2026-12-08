import { describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { SignedInHeader } from '../AppShell'

vi.mock('@/hooks/useAccount', () => ({
  useAccount: () => ({ data: { displayName: 'Pat Player', email: 'pat@example.com' } }),
}))

/**
 * M3 REVIEW, finding M3 (#1095): BUILD-PLAN 6.7 says path B "changes no path A screen". This is the account
 * menu that every signed-in person sees, a path A faction leader or a plain player included. #1333 added
 * "Your fields" to it with no condition. The screenshot check (#1356) never opens the menu, so it cannot see it.
 *
 * Skipped on purpose: it fails on master today. Remove `.skip` when the menu item is shown only to people who
 * run a field, and see it pass.
 */
function open() {
  const router = createMemoryRouter([{ path: '*', element: <SignedInHeader /> }], { initialEntries: ['/plans'] })
  render(<QueryClientProvider client={new QueryClient()}><RouterProvider router={router} /></QueryClientProvider>)
}

describe('M3 review: the account menu of a person with no field', () => {
  it.skip('has no "Your fields" item', async () => {
    open()
    await userEvent.click(screen.getByRole('button', { name: 'Account menu' }))
    expect(screen.getByRole('menuitem', { name: /Account settings/ })).toBeInTheDocument() // control: the menu is open
    expect(screen.queryByRole('menuitem', { name: /Your fields/ })).toBeNull()
  })
})
