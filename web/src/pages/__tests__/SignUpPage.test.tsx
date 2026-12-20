import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { clearSession, saveTokens } from '@/lib/session'
import { takeDetails } from '@/lib/signUp'

const ID = '0b6f6a1e-1d2c-4c7e-9a0b-6f3e2d1c0a99'
const VIEW = {
  eventId: ID, name: 'Winter Op 2027', fieldName: 'Cedar Hill Airsoft', location: 'Bastrop, TX',
  startsOn: '2027-01-16', startsAtTime: '10:00:00', endsAtTime: '15:00:00', timeZone: 'America/Chicago',
  isOpen: true, closesOn: '2027-01-15',
  sides: [{ name: 'BLUFOR', color: '#2EC4B6', cap: 60, taken: 48 }, { name: 'OPFOR', color: '#F97316', cap: 60, taken: 48 }],
  eyeProtection: 'Full-seal eye protection (ANSI Z87.1+)', fpsLimits: 'AEG max 400 FPS (0.20 g)',
  waiverUrl: 'https://cedarhill.example/waiver', organizer: 'Dee Marsh',
  questions: ['name', 'callsign', 'team', 'playWith'],
}
const PAGE = `GET /plan/api/sign-up/${ID}`
const ME = `GET /plan/api/sign-up/${ID}/me`
const SIGN_UP = `POST /plan/api/sign-up/${ID}`

beforeEach(() => {
  vi.restoreAllMocks()
  clearSession()
  sessionStorage.clear()
})

async function fill() {
  await userEvent.type(await screen.findByLabelText('Email'), 'dana.ruiz@example.com')
  await userEvent.type(screen.getByLabelText('Password'), 'long-enough-password')
  await userEvent.type(screen.getByLabelText(/^Name/), 'Dana Ruiz')
  await userEvent.type(screen.getByLabelText(/^Callsign/), 'VIPER')
  await userEvent.type(screen.getByLabelText('Play with (optional)'), 'KITE')
}

describe('K03: the sign-up page (#1090)', () => {
  it('has no side picker and no waiver tick box: the field assigns sides and the waiver is a link', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => new Response(null, { status: 401 }),
      [PAGE]: () => json(VIEW),
    }))
    renderAt(`/events/${ID}/sign-up`)

    const form = await screen.findByTestId('sign-up-fields')
    // Control: the form is really there, with its inputs, so the empty checkbox list below means something.
    expect(screen.getByLabelText('Email')).toBeInTheDocument()
    expect(screen.queryAllByRole('checkbox')).toHaveLength(0)
    expect(form).not.toHaveTextContent(/I (have )?(read|agree|accept)/i)
    const side = screen.getByLabelText('Side')
    expect(side).toBeDisabled()
    expect(side).toHaveTextContent('The field assigns sides')
    const waiver = screen.getByTestId('waiver-link')
    expect(waiver).toHaveAttribute('href', 'https://cedarhill.example/waiver')
    expect(waiver).toHaveTextContent("Read Cedar Hill Airsoft's waiver (you sign it at the gate)")
    expect(screen.getByLabelText('Password')).toHaveAttribute('minLength', '10')
    // M3 review M2 (#1156): no emergency-contact input and no "Only the organizer sees this" promise.
    expect(screen.queryByLabelText(/emergency/i)).toBeNull()
    expect(screen.queryByText(/Only the organizer sees this/)).toBeNull()
  })

  it('matches the board copy and calls the other side OPFOR', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => new Response(null, { status: 401 }),
      [PAGE]: () => json(VIEW),
    }))
    renderAt(`/events/${ID}/sign-up`)

    const page = await screen.findByTestId('sign-up-page')
    expect(screen.getByRole('heading', { name: 'Winter Op 2027' })).toBeInTheDocument()
    expect(page).toHaveTextContent('Cedar Hill Airsoft presents')
    expect(page).toHaveTextContent('Sat, Jan 16, 2027 · 10:00 – 15:00 · Cedar Hill Airsoft, Bastrop, TX')
    expect(screen.getByTestId('open-chip')).toHaveTextContent('Sign-up open until Jan 15')
    expect(screen.getByTestId('places')).toHaveTextContent('OPFOR48 of 60 taken12 places left')
    expect(page).toHaveTextContent('Cedar Hill Airsoft · Dee Marsh')
    expect(screen.getByRole('button', { name: 'Continue: confirm my email' })).toBeInTheDocument()
    expect(page.textContent).not.toMatch(/\bK0\d\b|#\d{3,}|playWith|emergencyContact|FieldEvent|signedUp/)
  })

  it('shows no emergency-contact input even when an old event still lists the question', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => new Response(null, { status: 401 }),
      [PAGE]: () => json({ ...VIEW, questions: [...VIEW.questions, 'emergencyContact'] }),
    }))
    renderAt(`/events/${ID}/sign-up`)
    await screen.findByTestId('sign-up-fields')
    expect(screen.getByLabelText(/^Callsign/)).toBeInTheDocument() // control: the form is there
    expect(screen.queryByLabelText(/emergency/i)).toBeNull()
  })

  it('keeps the details in the tab and goes to the code when the email is not confirmed yet', async () => {
    let entered = 0
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
      [PAGE]: () => json(VIEW),
      'POST /airsoft-api/auth/enter': () => {
        entered++
        return json({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600, created: true })
      },
      [SIGN_UP]: () => json({ reason: 'emailNotConfirmed', error: 'Confirm your email address first.' }, 403),
      'GET /plan/api/account/email-confirmation': () => json({ confirmed: false, email: 'dana.ruiz@example.com', confirmedAt: null, codeSentAt: 'now', codeExpiresAt: 'later' }),
    }))
    renderAt(`/events/${ID}/sign-up`)
    await fill()
    await userEvent.click(screen.getByRole('button', { name: 'Continue: confirm my email' }))

    expect(await screen.findByText('Check your email')).toBeInTheDocument()
    expect(entered).toBe(1)
    expect(takeDetails(ID)).toEqual({ name: 'Dana Ruiz', callsign: 'VIPER', team: '', playWith: 'KITE' })
  })

  it('shows the signed-up state to a confirmed player, with no form', async () => {
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [PAGE]: () => json(VIEW),
      [ME]: () => json({ status: 'signedUp', planId: 'p1', callsign: 'VIPER' }),
    }))
    renderAt(`/events/${ID}/sign-up`)

    expect(await screen.findByTestId('signed-up')).toHaveTextContent('You are signed up, VIPER')
    expect(screen.queryByTestId('sign-up-fields')).not.toBeInTheDocument()
  })
})

describe('K03: the code page finishes the sign-up (#1090)', () => {
  it('posts the kept details once the code is right, and only once', async () => {
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    sessionStorage.setItem(`blufor.signUp.${ID}`, JSON.stringify({ name: 'Dana Ruiz', callsign: 'VIPER', playWith: 'KITE' }))
    const posted: unknown[] = []
    const pending = { confirmed: false, email: 'dana.ruiz@example.com', confirmedAt: null, codeSentAt: 'now', codeExpiresAt: 'later' }
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
      'GET /plan/api/account/email-confirmation': () => json(pending),
      'POST /plan/api/account/email-confirmation/verify': () => json({ ...pending, confirmed: true }),
      [SIGN_UP]: (init) => {
        posted.push(JSON.parse(String(init?.body)))
        return json({ planId: 'p1', alreadyOnTheList: false })
      },
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
    }))
    renderAt(`/confirm-email?signup=${ID}&next=${encodeURIComponent(`/events/${ID}/sign-up`)}`)

    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => { expect(posted).toEqual([{ name: 'Dana Ruiz', callsign: 'VIPER', playWith: 'KITE' }]) })
    expect(sessionStorage.getItem(`blufor.signUp.${ID}`)).toBeNull()
  })

  it('posts nothing for a sign-up id that is not an event id', async () => {
    // The control: the id goes into an API path, so only a GUID is used.
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    const pending = { confirmed: false, email: 'dana.ruiz@example.com', confirmedAt: null, codeSentAt: 'now', codeExpiresAt: 'later' }
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: false }),
      'GET /plan/api/account/email-confirmation': () => json(pending),
      'POST /plan/api/account/email-confirmation/verify': () => json({ ...pending, confirmed: true }),
    }))
    renderAt('/confirm-email?signup=..%2F..%2Faccount')
    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByText('Email confirmed')).toBeInTheDocument()
  })
})
