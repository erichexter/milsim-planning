import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import { keepDetails } from '@/lib/signUp'

const PENDING = { confirmed: false, email: 'dana.ruiz@example.com', confirmedAt: null, codeSentAt: null, codeExpiresAt: null }

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('P02b: arriving here from a join link (#1005)', () => {
  const base = {
    'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
    'GET /plan/api/account/email-confirmation': () => json(PENDING),
    'POST /plan/api/account/email-confirmation': () => json({ ...PENDING, codeSentAt: 'now', codeExpiresAt: 'later' }),
  }

  it('says what happens next BEFORE the code is typed', async () => {
    /* A player has just put their name into a link a stranger posted. Telling them "waiting
     * for approval" only afterwards reads as a rejection. */
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ ...base }))
    renderAt('/confirm-email?join=raven-kestrel-ridge')

    const outcomes = await screen.findByTestId('join-outcomes')
    expect(outcomes).toHaveTextContent('you are in')
    expect(outcomes).toHaveTextContent('waiting for approval')
    expect(outcomes).toHaveTextContent('not the OPORD, the map or the nets')
  })

  it('shows none of that when the person did not come from a join link', async () => {
    // The control. Without it, "always show the block" passes the test above.
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ ...base }))
    renderAt('/confirm-email')

    await screen.findByText('Check your email')
    expect(screen.queryByTestId('join-outcomes')).not.toBeInTheDocument()
  })

  it('finishes the join itself once the code is right', async () => {
    /* They came from a link and confirmed their address. Making them go back and press join
     * again is a step they will not know to take. */
    const joined: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        ...base,
        'POST /plan/api/account/email-confirmation/verify': () => json({ ...PENDING, confirmed: true }),
        'POST /plan/api/join/raven-kestrel-ridge': () => {
          joined.push('yes')
          return json({ planId: 'p1', status: 'OnTheSide', alreadyOnTheList: false })
        },
        'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      }),
    )
    renderAt('/confirm-email?join=raven-kestrel-ridge')

    await screen.findByTestId('join-outcomes')
    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => { expect(joined).toHaveLength(1) })
  })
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

describe('K03: the sign-up is done before Continue shows (#1363)', () => {
  const EVENT = '84890868-135e-43f2-8056-1a42c540ba8d'
  const routes = (signUp: () => Promise<Response>, posted: string[]) =>
    routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
      'GET /plan/api/account/email-confirmation': () => json({ ...PENDING, codeSentAt: 'x', codeExpiresAt: 'y' }),
      'POST /plan/api/account/email-confirmation/verify': () => json({ ...PENDING, confirmed: true }),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      [`POST /plan/api/sign-up/${EVENT}`]: () => {
        posted.push('yes')
        return signUp()
      },
    })

  async function typeCode() {
    renderAt(`/confirm-email?signup=${EVENT}&next=${encodeURIComponent(`/events/${EVENT}/sign-up`)}`)
    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
  }

  it('holds "Email confirmed" until the sign-up post answers', async () => {
    /* Continue opens the sign-up page, and that page asks "am I signed up?" once. Shown while the post
     * was still on the wire, a fast tap got "no", and the player saw the form again (smoke K03 flake). */
    keepDetails(EVENT, { name: 'Ana Diaz', callsign: 'ANA' })
    let answer!: () => void
    const posted: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(routes(
      () => new Promise<Response>((done) => { answer = () => { done(json({ planId: 'p1' })) } }),
      posted,
    ))
    await typeCode()

    await waitFor(() => { expect(posted).toHaveLength(1) })
    expect(screen.queryByRole('heading', { name: 'Email confirmed' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Continue' })).not.toBeInTheDocument()

    answer()
    expect(await screen.findByRole('heading', { name: 'Email confirmed' })).toBeInTheDocument()
  })

  it('still confirms when the sign-up post fails', async () => {
    /* The control. A taken callsign must not leave the player on the code page with no way on. */
    keepDetails(EVENT, { name: 'Ana Diaz', callsign: 'ANA' })
    const posted: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(routes(
      () => Promise.resolve(json({ error: 'That callsign is taken.', reason: 'callsignTaken' }, 409)),
      posted,
    ))
    await typeCode()

    expect(await screen.findByRole('heading', { name: 'Email confirmed' })).toBeInTheDocument()
    expect(posted).toHaveLength(1)
  })
})
