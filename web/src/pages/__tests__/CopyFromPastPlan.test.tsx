import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const EVENT_DRAFT = {
  eventName: 'OP: KESTREL RIDGE', startsOn: '2099-12-12', startsAtTime: '', endsOn: '2099-12-13', endsAtTime: '',
  gateOpensAtTime: '', timeZone: 'America/Chicago', fieldName: 'Kestrel Ranch', eventSiteUrl: '',
}

const SOURCES = [
  { id: 'iron', sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: IRON RIDGE', startsOn: '2026-10-17', endsOn: '2026-10-18', players: 151, platoons: 5, squads: 14, sections: 3, nets: 8 },
  { id: 'old', sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: COLD STEEL', startsOn: '2026-02-20', endsOn: '2026-02-21', players: 90, platoons: 3, squads: 9, sections: 2, nets: 4 },
]

const CHOICE = { sourcePlanId: 'iron', label: 'Raven · OP: IRON RIDGE', shortName: 'Raven', units: true, briefing: false, radioNets: true }

beforeEach(() => {
  vi.restoreAllMocks()
  try { window.localStorage.clear() } catch { /* a private window has none */ }
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
  window.localStorage.setItem('blufor_draft:plan-new', JSON.stringify(EVENT_DRAFT))
})

const mount = (path: string, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      'GET /plan/api/plans/copy-sources': () => json(SOURCES),
      ...extra,
    }),
  )
  renderAt(path)
}

describe('C06: Copy from a past plan (#1039)', () => {
  it('offers the plans the leader led, with what each part brings, and never the players', async () => {
    mount('/plans/new')
    await userEvent.click(await screen.findByRole('button', { name: 'Copy from a past plan' }))
    const dialog = await screen.findByTestId('copy-dialog')
    expect(await within(dialog).findByText("Start Raven's plan for OP: KESTREL RIDGE from a plan you led before.")).toBeInTheDocument()
    expect(((await within(dialog).findByLabelText('Copy from')) as HTMLSelectElement).value).toBe('iron')

    const parts = within(dialog).getByTestId('copy-parts')
    expect(within(parts).getAllByRole('checkbox')).toHaveLength(3)
    expect(within(parts).getByText('5 platoons, 14 squads, names only')).toBeInTheDocument()
    expect(within(parts).getByText('8 nets; checked for conflicts again')).toBeInTheDocument()
    expect(within(parts).queryByText(/player/i)).not.toBeInTheDocument()
    expect(within(dialog).getByText(/Players and change requests are not copied/)).toBeInTheDocument()
  })

  it('keeps the choice with the step 1 draft and says what will be copied', async () => {
    mount('/plans/new')
    await userEvent.click(await screen.findByRole('button', { name: 'Copy from a past plan' }))
    const dialog = await screen.findByTestId('copy-dialog')
    await userEvent.click(await within(dialog).findByLabelText(/^Briefing: SOP, comms, what to bring/))
    await userEvent.click(within(dialog).getByRole('button', { name: "Copy into Raven's plan" }))

    expect(screen.queryByTestId('copy-dialog')).not.toBeInTheDocument()
    expect(screen.getByText(/Copying from Raven · OP: IRON RIDGE: platoons and squads, radio nets/)).toBeInTheDocument()
    expect(JSON.parse(window.localStorage.getItem('blufor_draft:plan-new-copy')!)).toEqual(CHOICE)
  })

  it('copies into the plan once step 2 has made it', async () => {
    window.localStorage.setItem('blufor_draft:plan-new-copy', JSON.stringify(CHOICE))
    let copied: unknown = null
    mount('/plans/new/side', {
      'POST /plan/api/plans': () => json({ id: 'p9' }, 201),
      'POST /plan/api/plans/p9/copy-from': (init) => {
        copied = JSON.parse(String(init?.body))
        return json({ platoons: 5, squads: 14, sections: 0, nets: 8 })
      },
    })
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))
    await vi.waitFor(() => expect(copied).toEqual({ sourcePlanId: 'iron', units: true, briefing: false, radioNets: true }))
    await vi.waitFor(() => expect(window.localStorage.getItem('blufor_draft:plan-new-copy')).toBeNull())
  })

  it('says so when the plan is made but the copy failed', async () => {
    window.localStorage.setItem('blufor_draft:plan-new-copy', JSON.stringify(CHOICE))
    mount('/plans/new/side', {
      'POST /plan/api/plans': () => json({ id: 'p9' }, 201),
      'POST /plan/api/plans/p9/copy-from': () => json({ error: 'This plan already has platoons.', reason: 'unitsExist' }, 409),
    })
    await userEvent.type(await screen.findByLabelText(/^Side name/), 'Task Force Raven')
    await userEvent.click(screen.getByRole('button', { name: 'Next: your people' }))
    expect(await screen.findByText(/Your plan is made, but the copy from Raven · OP: IRON RIDGE did not work/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Go on without it' })).toBeInTheDocument()
  })
})
