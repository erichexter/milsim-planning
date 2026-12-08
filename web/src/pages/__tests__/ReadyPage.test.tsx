import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const RECRUITING = {
  sideName: 'Raven', slug: 'raven-kestrel-ridge', isOpen: true, closesAt: null, openCount: 0,
  onTheSide: 164, waitingForApproval: 0, waitlisted: 0, placesToClaim: 17,
  cap: 200, waitlistWhenFull: true, approveOffListJoins: true,
  eventName: 'OP: KESTREL RIDGE', startsOn: '2026-12-12',
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (recruiting: object = RECRUITING, route = '/plans/p1/ready') => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/recruiting': () => json(recruiting),
    }),
  )
  return renderAt(route)
}

describe('C04, "Raven is ready" (#1008)', () => {
  it('says the side is ready and counts what the import really made', async () => {
    mount()
    expect(await screen.findByRole('heading', { name: 'Raven is ready' })).toBeInTheDocument()
    const summary = screen.getByTestId('ready-summary')
    expect(summary).toHaveTextContent('164 on Raven')
    expect(summary).toHaveTextContent('17 places to claim')
    expect(summary).toHaveTextContent('your link is live')
  })

  it('does not claim "nobody emailed yet", because nothing records whether anybody was', async () => {
    /* The board says it. The data cannot back it: no field records that an invite was sent, so
     * the line would be true for somebody who was emailed an hour ago and wrong in the other
     * direction too. A number or a claim the product cannot compute is worse than a gap. */
    mount()
    await screen.findByTestId('ready-summary')
    expect(screen.queryByText(/nobody emailed/i)).not.toBeInTheDocument()
  })

  it('shows the live link with the share buttons', async () => {
    mount()
    const link = await screen.findByTestId('ready-link')
    expect(link).toHaveTextContent('/plan/join/raven-kestrel-ridge')
    expect(screen.getByTestId('share-facebook')).toBeInTheDocument()
    expect(screen.getByTestId('share-text')).toBeInTheDocument()
  })

  it('gives the copy icon a 44 px touch target on a phone and 32 px with a mouse (M2 review M3)', async () => {
    /* #1084 names the C04 copy icon. A 16-px icon with p-1.5 was 28 px square. happy-dom has no layout,
     * so this reads the size classes; the E04 copy button uses the same ones. */
    mount()
    const copy = await screen.findByRole('button', { name: 'Copy the join link' })
    const cls = copy.className.split(/\s+/)
    expect(cls).toEqual(expect.arrayContaining(['h-11', 'w-11', 'md:h-8', 'md:w-8']))
    expect(cls).not.toContain('p-1.5')
  })

  it('says a closed link is closed', async () => {
    mount({ ...RECRUITING, isOpen: false })
    expect(await screen.findByTestId('ready-summary')).toHaveTextContent('your link is closed')
  })

  it('offers claim links with the real number of places', async () => {
    mount()
    const row = await screen.findByTestId('next-claims')
    expect(row).toHaveTextContent('Send claim links to the 17 places')
    expect(row.querySelector('a')).toHaveAttribute('href', '/plans/p1/recruiting/places')
  })

  it('says "1 place" for one', async () => {
    mount({ ...RECRUITING, placesToClaim: 1 })
    expect(await screen.findByTestId('next-claims')).toHaveTextContent('to the 1 place')
  })

  it('leaves the claim row out when there is nobody to send one to', async () => {
    /* The control. Without it, "always show the row" passes the test above and a leader whose
     * import had every address is told to message people who do not exist. */
    mount({ ...RECRUITING, placesToClaim: 0 })
    await screen.findByTestId('ready-next')
    expect(screen.queryByTestId('next-claims')).not.toBeInTheDocument()
  })

  it('draws only next steps that lead somewhere', async () => {
    /* The board draws five. Units is an open pull request and the briefing and the mass email
     * have no page or endpoint, so those rows are not drawn: a button to nowhere reads as a bug.
     * This fails the day a row appears without a real route behind it, so somebody has to look. */
    mount()
    const list = await screen.findByTestId('ready-next')
    const links = [...list.querySelectorAll('a')].map((a) => a.getAttribute('href'))
    expect(links).toEqual(['/plans/p1/recruiting/places', '/plans/p1/map'])
  })
})

describe('Plan my side opens the link', () => {
  const finish = async (recruiting: object) => {
    const opened: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1': () => json({ id: 'p1', sideName: 'Task Force Raven', shortName: 'Raven' }),
        'GET /plan/api/plans/p1/recruiting': () => json(recruiting),
        'POST /plan/api/plans/p1/recruiting/link': () => {
          opened.push('open')
          return json({ ...RECRUITING })
        },
      }),
    )
    renderAt('/plans/p1/people')
    await userEvent.click(await screen.findByRole('button', { name: 'Create Raven' }))
    await screen.findByTestId('ready')
    return opened
  }

  it('opens the link when the side has none, because C04 promises a live one', async () => {
    /* A new account reached C04 with no link card at all: the link was only ever made by pressing
     * "Open the link" on the Recruiting page. The board says "your link is live". */
    expect(await finish({ ...RECRUITING, slug: null })).toEqual(['open'])
  })

  it('leaves an existing link alone', async () => {
    /* The control. Opening the link also clears a manual close, so doing it blindly would reopen
     * a link a leader had shut on purpose the moment they came back to this step. */
    expect(await finish(RECRUITING)).toEqual([])
  })
})

describe('Plan my side now ends here', () => {
  it('lands on C04 after step 3, not on the Recruiting page', async () => {
    /* NO TEST ASSERTED WHERE THE WIZARD ENDS. Redirecting it broke nothing, which means it would
     * have been invisible had it regressed. */
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1': () => json({ id: 'p1', sideName: 'Task Force Raven', shortName: 'Raven' }),
        'GET /plan/api/plans/p1/recruiting': () => json(RECRUITING),
      }),
    )
    const { router } = renderAt('/plans/p1/people')

    await userEvent.click(await screen.findByRole('button', { name: 'Create Raven' }))
    await screen.findByTestId('ready')
    expect(router.state.location.pathname).toBe('/plans/p1/ready')
  })
})
