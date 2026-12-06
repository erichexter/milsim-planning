import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const PENDING = { confirmed: false, email: 'dana.ruiz@example.com', confirmedAt: null, codeSentAt: null, codeExpiresAt: null }

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('Q18 confirm your email with a 6-digit code', () => {
  it('sends a code on open, accepts a pasted code and confirms', async () => {
    const sent: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
        'GET /plan/api/account/email-confirmation': () => json(PENDING),
        'POST /plan/api/account/email-confirmation': () => {
          sent.push('code')
          return json({ ...PENDING, codeSentAt: 'now', codeExpiresAt: 'later' })
        },
        'POST /plan/api/account/email-confirmation/verify': (init) => {
          expect(JSON.parse(init!.body as string)).toEqual({ code: '481205' })
          return json({ ...PENDING, confirmed: true })
        },
      }),
    )
    renderAt('/confirm-email')
    expect(await screen.findByRole('heading', { name: 'Check your email' })).toBeInTheDocument()
    await waitFor(() => expect(sent).toHaveLength(1))
    expect(screen.getByText('dana.ruiz@example.com')).toBeInTheDocument()

    const first = screen.getByLabelText('Digit 1')
    await userEvent.click(first)
    await userEvent.paste('481 205')
    expect(screen.getByLabelText('Digit 6')).toHaveValue('5')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByRole('heading', { name: 'Email confirmed' })).toBeInTheDocument()
  })

  it('shows the server reason for a wrong code', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
        'GET /plan/api/account/email-confirmation': () => json({ ...PENDING, codeSentAt: 'x', codeExpiresAt: 'y' }),
        'POST /plan/api/account/email-confirmation/verify': () =>
          json({ error: 'That code is not right. Check the email and try again.', reason: 'wrongCode' }, 400),
      }),
    )
    renderAt('/confirm-email')
    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('000000')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByText('That code is not right. Check the email and try again.')).toBeInTheDocument()
  })
})
