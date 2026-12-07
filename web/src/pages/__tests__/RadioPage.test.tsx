import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const API = '/plan/api/plans/p1/radio'

const ch = (id: string, label: string, f: number, needsLicense = false, lowPower = false) => ({ id, label, frequencyMHz: f, needsLicense, lowPower })
const FRS1 = ch('FRS1', 'FRS 1', 462.5625)
const FRS3 = ch('FRS3', 'FRS 3', 462.6125)
const GMRS20 = ch('GMRS20', 'GMRS 20', 462.675, true)
const MURS1 = ch('MURS1', 'MURS 1', 151.82)

const VIEW = {
  sideName: 'Task Force Raven',
  shortName: 'Raven',
  region: { id: 'US', name: 'United States', note: 'GMRS needs a license (one per family, covers the whole family).' },
  regions: [
    { id: 'US', name: 'United States', note: '' },
    { id: 'EU', name: 'Europe', note: '' },
  ],
  channels: [FRS1, FRS3, GMRS20, MURS1],
  marshal: MURS1,
  nets: [
    { id: 'n1', name: 'Command', unitKind: 'side', unitId: null, unitName: 'Raven command', primary: GMRS20, alternate: null, check: 'license' },
    { id: 'n2', name: 'Anvil', unitKind: 'platoon', unitId: 'pl2', unitName: '2nd Platoon', primary: FRS3, alternate: null, check: 'conflict' },
    { id: 'n3', name: 'Spear', unitKind: 'platoon', unitId: 'pl5', unitName: '5th Platoon', primary: FRS3, alternate: FRS1, check: 'conflict' },
  ],
  conflicts: [{ channelLabel: 'FRS 3', frequencyMHz: 462.6125, nets: ['Anvil', 'Spear'], marshal: false }],
  canEdit: true,
  units: [
    { id: 'pl2', kind: 'platoon', name: '2nd Platoon' },
    { id: 'sq1', kind: 'squad', name: '1-1 Viper' },
  ],
  log: [{ at: '2026-12-04T21:10:00Z', who: 'ATLAS', text: 'Spear primary FRS 5 -> FRS 3' }],
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (view: object = VIEW, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [`GET ${API}`]: () => json(view), ...extra }),
  )
  renderAt('/plans/p1/radio')
}

describe('CM2: Radio (#1032)', () => {
  it('lists the nets with their check, the marshal net reserved, and the conflict named', async () => {
    mount()
    const table = await screen.findByTestId('nets')
    // Header, three nets, and the marshals row.
    expect(within(table).getAllByRole('row')).toHaveLength(5)
    expect(within(table).getAllByText('Conflict')).toHaveLength(2)
    expect(within(table).getByText('License')).toBeInTheDocument()
    expect(within(table).getByText('Reserved')).toBeInTheDocument()
    expect(screen.getByTestId('conflict')).toHaveTextContent('FRS 3 (462.6125) is used by Anvil and Spear')
    expect(screen.getByTestId('region-line')).toHaveTextContent('Region: United States · FRS, GMRS (license needed), MURS · event marshals: MURS 1')
    expect(screen.getByText('FRS channels need Part 95 FRS-certified radios. A radio programmed from a CHIRP file is not one.')).toBeInTheDocument()
  })

  it('offers only the region list when adding a net, and sends the chosen unit', async () => {
    let sent: unknown = null
    mount(VIEW, {
      [`POST ${API}/nets`]: (init) => {
        sent = JSON.parse(String(init?.body))
        return json(VIEW)
      },
    })
    await userEvent.click(await screen.findByRole('button', { name: /Add net/ }))
    const form = screen.getByTestId('net-form')
    const primary = within(form).getByLabelText(/Primary/) as HTMLSelectElement
    // Every option is a region channel, plus the disabled prompt: nothing can be typed in.
    const values = Array.from(primary.options).map((o) => o.value).filter(Boolean)
    expect(values).toEqual(['FRS1', 'FRS3', 'GMRS20', 'MURS1'])
    expect(primary.tagName).toBe('SELECT')

    await userEvent.type(within(form).getByLabelText(/Net name/), 'Hammer')
    await userEvent.selectOptions(within(form).getByLabelText('Unit'), 'sq1')
    await userEvent.selectOptions(primary, 'FRS1')
    await userEvent.click(within(form).getByRole('button', { name: 'Add net' }))
    await vi.waitFor(() => expect(sent).toEqual({ name: 'Hammer', platoonId: null, squadId: 'sq1', primaryChannel: 'FRS1', alternateChannel: null }))
  })

  it('shows the change log to staff', async () => {
    mount()
    const log = await screen.findByTestId('change-log')
    expect(within(log).getByText('Spear primary FRS 5 -> FRS 3')).toBeInTheDocument()
    expect(within(log).getByText(/ATLAS/)).toBeInTheDocument()
  })

  it('shows a player their nets with no editing and no change log', async () => {
    mount({ ...VIEW, canEdit: false, conflicts: [], log: [], units: [], nets: [VIEW.nets[0]] })
    expect(await screen.findByTestId('nets')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Add net/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Edit/ })).not.toBeInTheDocument()
    expect(screen.queryByTestId('change-log')).not.toBeInTheDocument()
    expect(screen.queryByTestId('conflict')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: /CHIRP CSV/ })).toBeInTheDocument()
  })

  it('shows the refusal when a region change would strand a net', async () => {
    mount(VIEW, {
      [`PUT ${API}/settings`]: () =>
        json({ error: 'Anvil uses a channel that Europe does not allow. Move or remove it first.', reason: 'netsOutsideRegion' }, 409),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Change region' }))
    const form = screen.getByTestId('region-form')
    await userEvent.selectOptions(within(form).getByLabelText('Region'), 'EU')
    await userEvent.click(within(form).getByRole('button', { name: 'Save' }))
    expect(await screen.findByText(/Europe does not allow/)).toBeInTheDocument()
  })
})
