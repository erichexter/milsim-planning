import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { readSession } from '@/lib/session'

beforeEach(() => vi.restoreAllMocks())

describe('A01 sign in or create account', () => {
  it('shows the one form with the shared-session note', async () => {
    renderAt('/sign-in')
    expect(await screen.findByRole('heading', { name: 'Sign in to BLUFOR' })).toBeInTheDocument()
    expect(screen.getByText(/also signs you in to the Tracking web app/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Tracking' })).toHaveAttribute('href', '/airsoft/')
  })

  it('A04: a wrong password keeps the email and offers a reset', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'POST /airsoft-api/auth/enter': () => json({ error: 'x', reason: 'wrongPassword', created: false }, 401) }),
    )
    renderAt('/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'dana.ruiz@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'not-the-password')
    await userEvent.click(screen.getByRole('button', { name: 'Continue' }))
    expect(await screen.findByText('That password does not match the account for dana.ruiz@example.com.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Reset password' })).toBeInTheDocument()
    expect(screen.getByLabelText('Email')).toHaveValue('dana.ruiz@example.com')
    expect(readSession()).toBeNull()
  })

  it('A04: lockout and no connection each get their own message', async () => {
    const f = vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'POST /airsoft-api/auth/enter': () => json({ error: 'x', reason: 'lockedOut' }, 401) }),
    )
    renderAt('/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'a@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'whatever-123')
    await userEvent.click(screen.getByRole('button', { name: 'Continue' }))
    expect(await screen.findByText('Sign-in is paused for 5 minutes after 5 wrong passwords.')).toBeInTheDocument()

    f.mockRejectedValue(new TypeError('Failed to fetch'))
    await userEvent.click(screen.getByRole('button', { name: 'Continue' }))
    expect(await screen.findByText('BLUFOR could not be reached. Check your connection and try again.')).toBeInTheDocument()
  })

  it('a new email lands on A02 "Account made" with the session saved', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'POST /airsoft-api/auth/enter': () => json({ created: true, accessToken: 'acc', refreshToken: 'ref', expiresIn: 3600 }),
        'GET /plan/api/account': () => json({ ...ACCOUNT, email: 'jordan.fry@example.com', displayName: null, createdAt: new Date().toISOString() }),
      }),
    )
    const { router } = renderAt('/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'jordan.fry@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'a-long-password')
    await userEvent.click(screen.getByRole('button', { name: 'Continue' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/welcome'))
    expect(await screen.findByRole('heading', { name: 'Account made' })).toBeInTheDocument()
    expect(readSession()?.token).toBe('acc')
    expect(localStorage.getItem('fc_refresh')).toBe('ref')
    await waitFor(() => expect(screen.getByText('New account for jordan.fry@example.com.')).toBeInTheDocument())
  })

  it('an expired session shows the A04 notice with the email filled in', async () => {
    localStorage.setItem('blufor_last_email', 'dana.ruiz@example.com')
    renderAt('/sign-in?notice=expired')
    expect(await screen.findByText('Your session expired. Sign in again.')).toBeInTheDocument()
    expect(screen.getByLabelText('Email')).toHaveValue('dana.ruiz@example.com')
  })

  it('ignores an off-site next= after sign-in', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'POST /airsoft-api/auth/enter': () => json({ created: false, accessToken: 'acc', refreshToken: 'ref', expiresIn: 3600 }),
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      }),
    )
    const { router } = renderAt('/sign-in?next=//evil.example/steal')
    await userEvent.type(await screen.findByLabelText('Email'), 'ctan@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'raven-baron-2026')
    await userEvent.click(screen.getByRole('button', { name: 'Continue' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/plans'))
  })
})
