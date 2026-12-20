import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { BriefingSection, MyAssignment, RadioView } from '@/lib/api'

/**
 * The A4 print briefing, board B04 (#1025).
 *
 * The page asks the same endpoints as the player view, and the SERVER filters by role. So the leaders-only
 * test below plays the server: it returns the leaders' annex to a squad leader and withholds it from a
 * plain player, and checks that the page prints exactly what it was given. The control is the squad
 * leader: without it, "the player does not see the annex" would also pass if the page never drew it at all.
 */

const sec = (id: string, title: string, body: string, over: Partial<BriefingSection> = {}): BriefingSection => ({
  id, factionPlanId: 'p1', title, bodyMarkdown: body, order: 0, attachments: [],
  audience: 'everyone', inTracking: false, publishedAt: '2026-12-03T10:00:00Z', publishedBy: 'ATLAS',
  hasUnpublishedChanges: false, lock: null, ...over,
})

const SITUATION = sec('s1', 'Situation', 'OPFOR has held the town of Kestrel.')
const MISSION = sec('s2', 'Mission (OPORD)', 'Hold **OBJ HAMMER** until ENDEX.')
const ANNEX = sec('s3', 'Leaders annex', 'Reserve moves at 11:00.', { audience: 'leaders' })
const DRAFT = sec('s4', 'Half-written plan', 'Not ready.', { publishedAt: null, publishedBy: null })

const ch = (label: string, frequencyMHz: number, needsLicense = false) => ({ id: label, label, frequencyMHz, needsLicense, lowPower: false })
const RADIO = {
  sideName: 'Task Force Raven', shortName: 'Raven', region: { id: 'us', name: 'US' }, regions: [], channels: [], marshal: null,
  nets: [
    { id: 'n1', name: 'Command', unitKind: 'side', unitId: null, unitName: 'Raven', primary: ch('GMRS 20', 462.675, true), alternate: ch('GMRS 18', 462.625, true), check: 'ok' },
    { id: 'n2', name: 'Hammer (1st Plt)', unitKind: 'platoon', unitId: 'u1', unitName: '1st Plt', primary: ch('FRS 1', 462.5625), alternate: null, check: 'conflict' },
  ],
  conflicts: [], canEdit: false, units: [], log: [],
} as unknown as RadioView

const ME: MyAssignment = {
  id: 'm1', name: 'Viper', callsign: 'VIPER', teamAffiliation: null, role: 'squadLeader',
  platoon: { id: 'u1', name: '1st Platoon' }, squad: { id: 'u2', name: '1-1 Viper' }, isAssigned: true,
}

let sent: string[] = []
function fake(sections: BriefingSection[], opts: { radio?: RadioView | null; me?: MyAssignment } = {}) {
  sent = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const path = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    sent.push(path)
    if (path === '/plan/api/account') return json(ACCOUNT)
    if (path === '/plan/api/plans/p1/info-sections?view=published') return json(sections)
    if (path === '/plan/api/plans/p1/info-sections') throw new Error('The print page must ask for the published view, not the editor list')
    if (path === '/plan/api/plans/p1/radio') return json(opts.radio === undefined ? RADIO : opts.radio)
    if (path === '/plan/api/plans/p1/my-assignment') return json(opts.me ?? ME)
    throw new Error(`Unexpected fetch: ${path}`)
  })
}

beforeEach(() => saveTokens({ accessToken: 'a', refreshToken: 'r' } as never))
afterEach(() => vi.restoreAllMocks())

const sheet = async () => within(await screen.findByTestId('brief-sheet'))

describe('B04 print briefing', () => {
  it('prints the header, the published sections, the comms table and the unit', async () => {
    fake([SITUATION, MISSION])
    renderAt('/plans/p1/briefing/print')
    const s = await sheet()
    expect(s.getByRole('heading', { level: 1 }).textContent).toBe('OP: KESTREL RIDGE')
    expect(s.getByText('Dec 12–13, 2026 · Kestrel Ranch')).toBeTruthy()
    // The reader's own unit is on the sheet, as the board draws it.
    expect(s.getByText(/Briefing for Task Force Raven \(BLUFOR\) · VIPER, 1st Platoon · 1-1 Viper/)).toBeTruthy()
    expect(s.getByRole('heading', { name: 'Situation' })).toBeTruthy()
    expect(s.getByText('OBJ HAMMER').tagName).toBe('STRONG')
    // Comms: the channel and four-decimal MHz as the board shows them.
    const comms = within(s.getByTestId('brief-comms'))
    expect(comms.getByText('462.6750')).toBeTruthy()
    expect(comms.getByText('GMRS 18 · 462.6250')).toBeTruthy()
    expect(comms.getByText(/GMRS 20, GMRS 18 need a license/)).toBeTruthy()
    expect(comms.getByText(/Hammer \(1st Plt\) shares a channel/)).toBeTruthy()
    expect(s.getByRole('heading', { name: 'Your unit' })).toBeTruthy()
    expect(s.getByText(/Printed [A-Z][a-z]{2} \d{1,2}, \d{4}/)).toBeTruthy()
  })

  it('names the opposing side OPFOR and shows no internal label', async () => {
    fake([SITUATION])
    renderAt('/plans/p1/briefing/print')
    const text = (await screen.findByTestId('brief-sheet')).textContent ?? ''
    expect(text.length).toBeGreaterThan(200)
    expect(text).not.toMatch(/\b(REDFOR|ENEMY SIDE|TODO|undefined|null)\b/)
    // The side line says BLUFOR for ours; the situation text the leader wrote names OPFOR.
    expect(text).toContain('(BLUFOR)')
    expect(text).toContain('OPFOR has held')
  })

  it('does not print a draft section', async () => {
    fake([SITUATION, DRAFT])
    renderAt('/plans/p1/briefing/print')
    const s = await sheet()
    expect(s.getByRole('heading', { name: 'Situation' })).toBeTruthy()
    expect(s.queryByText('Half-written plan')).toBeNull()
  })

  it('leaves leaders-only sections off the sheet, even for a leader who is sent them (M2, #1248)', async () => {
    // The reader view gives staff every published section. The sheet goes to the whole side, so it must
    // print only the "everyone" ones. Control: Situation (everyone) is printed, so an empty sheet cannot pass.
    const CO = sec('s5', 'Co-leaders plan', 'Fallback is Route Blue.', { audience: 'coLeaders' })
    fake([SITUATION, ANNEX, CO])
    renderAt('/plans/p1/briefing/print', { overview: { ...DEFAULT_OVERVIEW, planId: 'p1', myRole: 'coLeader' } })
    const s = await sheet()
    expect(s.getByRole('heading', { name: 'Situation' })).toBeTruthy()
    expect(s.queryByText('Leaders annex')).toBeNull()
    expect(s.queryByText(/Reserve moves/)).toBeNull()
    expect(s.queryByText('Co-leaders plan')).toBeNull()
    expect(s.queryByText(/Fallback is Route Blue/)).toBeNull()
    // The leader is told, on screen only, why two sections are missing.
    expect(s.getByTestId('brief-left-out').textContent).toMatch(/2 sections are for leaders only/)
  })

  it('shows no left-out note when every published section is for everyone', async () => {
    fake([SITUATION, MISSION])
    renderAt('/plans/p1/briefing/print')
    await sheet()
    expect(screen.queryByTestId('brief-left-out')).toBeNull()
  })

  it('says so, and prints no sections, when nothing is published', async () => {
    fake([DRAFT], { radio: { ...RADIO, nets: [] } as RadioView })
    renderAt('/plans/p1/briefing/print')
    expect((await screen.findByTestId('brief-empty')).textContent).toMatch(/not published the briefing/)
    expect(screen.queryByTestId('brief-comms')).toBeNull()
  })

  it('shows a refusal when the reader has no place on the side', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const path = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
      if (path === '/plan/api/account') return json(ACCOUNT)
      if (path.includes('/info-sections')) return json({ error: 'No' }, 404)
      return json(RADIO)
    })
    renderAt('/plans/p1/briefing/print')
    await waitFor(() => expect(screen.getByText('You do not have a place on this side.')).toBeTruthy())
  })

  it('hides the plan chrome when printing', async () => {
    fake([SITUATION])
    const { container } = renderAt('/plans/p1/briefing/print')
    await sheet()
    // Every chrome block that sits around the sheet carries the print-hide mark; the sheet does not.
    expect(container.querySelectorAll('[data-print-hide]').length).toBeGreaterThanOrEqual(3)
    expect(screen.getByTestId('brief-sheet').closest('[data-print-hide]')).toBeNull()
  })
})
