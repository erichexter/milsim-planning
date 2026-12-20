import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  try { window.localStorage.clear() } catch { /* a private window has none */ }
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = () => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
    }),
  )
  renderAt('/plans/new')
}

describe('C01: Plan my side, step 1 (#993)', () => {
  it('asks the board\'s question and shows the three steps', async () => {
    mount()
    expect(await screen.findByRole('heading', { name: 'Which event is your side playing?' })).toBeInTheDocument()
    expect(screen.getByText('Plan my side · takes about 2 minutes')).toBeInTheDocument()

    const stepper = screen.getByTestId('stepper')
    expect(stepper).toHaveTextContent('Event')
    expect(stepper).toHaveTextContent('Your side')
    expect(stepper).toHaveTextContent('Your people')
  })

  it('offers a person with no field a way to start their first field', async () => {
    mount()
    await screen.findByRole('heading', { name: 'Which event is your side playing?' })
    expect(screen.getByRole('link', { name: 'Start with your field' })).toHaveAttribute('href', '/fields')
  })

  it('will not go on until the required answers are there', async () => {
    mount()
    await userEvent.click(await screen.findByRole('button', { name: 'Next: your side' }))

    expect(await screen.findByText('Give the event a name.')).toBeInTheDocument()
    expect(screen.getByText('Say when the game starts.')).toBeInTheDocument()
    expect(screen.getByText('Say where the game is.')).toBeInTheDocument()
  })

  it('names the time zone it took from the field, and lets the leader change it', async () => {
    mount()
    await userEvent.type(await screen.findByLabelText(/^Field/), 'Kestrel Ranch, Dripping Springs, TX')

    expect(await screen.findByTestId('zone-line')).toHaveTextContent('Central')
    expect(screen.getByTestId('zone-line')).toHaveTextContent('from the field')

    await userEvent.click(screen.getByRole('button', { name: 'Change' }))
    const picker = await screen.findByLabelText('Time zone')
    await userEvent.selectOptions(picker, 'America/Denver')

    expect(await screen.findByTestId('zone-line')).toHaveTextContent('Mountain')
  })

  it('offers Copy from a past plan, now that C06 is built (#1039)', async () => {
    // The link stayed out until it went somewhere. C06 is CopyFromPastPlan.test.tsx.
    mount()
    await screen.findByRole('heading', { name: 'Which event is your side playing?' })
    expect(screen.getByRole('button', { name: 'Copy from a past plan' })).toBeInTheDocument()
  })

  it('keeps what was typed if the tab closes', async () => {
    mount()
    await userEvent.type(await screen.findByLabelText(/^Event name/), 'OP: KESTREL RIDGE')

    // The draft is written to this device, which is what X01 promises.
    const stored = Object.keys(window.localStorage).find((k) => k.includes('plan-new'))
    expect(stored).toBeTruthy()
    expect(window.localStorage.getItem(stored!)).toContain('OP: KESTREL RIDGE')
  })

  it('says the plan is private, and never names BLUFOR to the event', async () => {
    mount()
    expect(
      await screen.findByText(/Your plan is private to you and your co-leaders/),
    ).toBeInTheDocument()
    expect(screen.getByText(/The event and OPFOR never need BLUFOR/)).toBeInTheDocument()
  })
})
