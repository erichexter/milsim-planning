import { describe, expect, it } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, Link, RouterProvider } from 'react-router'
import { ProductSwitcher, TRACKING_URL } from '../AppShell'

/**
 * The link back to BLUFOR Tracking (#1219). Tracking's header links to "/plan" with a plain anchor (airsoft-app#49).
 * Planning must do the same the other way: a router link would add Planning's base and send people to "/plan/airsoft/".
 * The app runs with basename "/plan" (main.tsx); the shared test helper has none, so this test sets it.
 */
function inApp(element: React.ReactNode) {
  const router = createMemoryRouter([{ path: '*', element }], { basename: '/plan', initialEntries: ['/plan/plans'] })
  render(<RouterProvider router={router} />)
}

describe('product switcher link to Tracking (#1219)', () => {
  it('is a plain anchor to /airsoft/ even when the router has the /plan base', () => {
    inApp(<ProductSwitcher />)
    const link = screen.getAllByRole('link', { name: 'Tracking' })[0]
    expect(link).toHaveAttribute('href', TRACKING_URL)
    expect(TRACKING_URL).toBe('/airsoft/')
  })

  it('the phone menu links the same way', async () => {
    inApp(<ProductSwitcher />)
    await userEvent.click(screen.getByRole('button', { name: /Planning/ }))
    const items = screen.getAllByRole('menuitem', { name: 'Tracking' })
    expect(items).toHaveLength(1)
    expect(items[0]).toHaveAttribute('href', '/airsoft/')
  })

  it('CONTROL: a router link to the same path would get the base, which is the bug this guards', () => {
    inApp(<Link to="/airsoft/">Tracking</Link>)
    expect(screen.getByRole('link', { name: 'Tracking' })).toHaveAttribute('href', '/plan/airsoft/')
  })
})
