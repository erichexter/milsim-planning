import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { ImportPreview, PlayerRow } from '@/lib/importApi'

const PLAN = { id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', shortName: 'Raven' }

const player = (over: Partial<PlayerRow>): PlayerRow => ({
  name: 'Somebody', email: null, callsign: null, discordName: null, team: null,
  ticketType: null, ticketNumber: null, phone: null, buyerEmail: null,
  sourceRows: [1], isPlaceToClaim: true, issues: [], ...over,
})

/* Board R04's own rows: a taken callsign, one Tracking cannot store, and a row with nothing to keep. */
const PREVIEW: ImportPreview = {
  sourceKind: 'DelimitedText',
  fileName: 'raven-signups-dec3.csv',
  fatalMessage: null,
  isFatal: false,
  alreadyOnList: [],
  columns: [
    { index: 0, sourceColumn: 'full_name', field: 'Name', confidence: 'High', exampleValues: ['Dana Ruiz', 'Marcus Lee'], isOverride: false, isLocked: false },
    { index: 1, sourceColumn: 'email', field: 'Email', confidence: 'High', exampleValues: ['dana.ruiz@example.com'], isOverride: false, isLocked: false },
    { index: 2, sourceColumn: 'callsign', field: 'Callsign', confidence: 'High', exampleValues: ['VIPER', 'KNOX'], isOverride: false, isLocked: false },
    { index: 3, sourceColumn: 't_shirt', field: 'DoNotImport', confidence: 'None', exampleValues: ['L', 'M'], isOverride: false, isLocked: false },
  ],
  players: [
    player({
      name: 'Ben Kerr', email: 'b.kerr@example.com', callsign: 'VIPER', isPlaceToClaim: false, sourceRows: [18],
      issues: [{ kind: 'DuplicateCallsign', sourceRow: 18, message: "Imported. VIPER is Dana Ruiz's; Ben is asked to pick another.", suggestion: null, stillImported: true }],
    }),
    player({
      name: 'Piotr Nowak', email: 'p.nowak@example.com', callsign: 'ŻUBR', isPlaceToClaim: false, sourceRows: [33],
      issues: [{ kind: 'UnstorableCallsign', sourceRow: 33, message: 'Imported. Tracking cannot store Ż; we suggest ZUBR.', suggestion: 'ZUBR', stillImported: true }],
    }),
    player({ name: 'Rae Lin', email: 'rae.lin@example.com', isPlaceToClaim: false, sourceRows: [4, 40] }),
  ],
  issues: [
    { kind: 'NothingToKeep', sourceRow: 27, message: 'Row 27 has no name and no email, so there is nothing to keep.', suggestion: null, stillImported: false },
  ],
  summary: {
    newPlayers: 6, updatesAndMergedRepeats: 31, callsignsToFix: 2, errors: 1,
    sourceRowCount: 40, afterSideFilter: 40, withEmail: 39, newWithEmail: 6, placesToClaim: 0,
  },
}

const ROUTE = '/plans/p1/roster/import'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

interface Calls { preview: string[]; commit: string[] }

function mount(preview: ImportPreview = PREVIEW, links: { name: string; token: string }[] = []) {
  const calls: Calls = { preview: [], commit: [] }
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    if (url === '/plan/api/account') return json(ACCOUNT)
    if (url === '/plan/api/plans/p1') return json(PLAN)
    if (url.startsWith('/plan/api/plans/p1/import/preview')) {
      calls.preview.push(url)
      const body = init?.body
      if (body instanceof FormData) calls.preview.push(String(body.get('overrides') ?? ''))
      return json(preview)
    }
    if (url.startsWith('/plan/api/plans/p1/import/commit')) {
      calls.commit.push(url)
      return json({ added: 6, updated: 31, placesToClaim: links.length, links, emailed: 0 })
    }
    throw new Error(`Unexpected fetch: ${url}`)
  })
  renderAt(ROUTE)
  return calls
}

const FILE = () => new File(['full_name,email\n'], 'raven-signups-dec3.csv', { type: 'text/csv' })

async function upload() {
  await screen.findByTestId('roster-import')
  await userEvent.upload(screen.getByLabelText('Roster file'), FILE())
}

describe('Import players from a CSV: match columns and check rows (#1001)', () => {
  it('shows every column with example values and the field it was matched to', async () => {
    mount()
    await upload()

    const rows = await screen.findByTestId('column-rows')
    expect(within(rows).getByText('full_name')).toBeInTheDocument()
    expect(within(rows).getByText('Dana Ruiz, Marcus Lee')).toBeInTheDocument()
    expect(within(rows).getByLabelText('Roster field for full_name')).toHaveValue('Name')
    expect(within(rows).getByLabelText('Roster field for t_shirt')).toHaveValue('DoNotImport')
    expect(screen.getByRole('button', { name: 'Check 40 rows' })).toBeInTheDocument()
  })

  it('sends the leader’s column choice back and re-reads the file', async () => {
    const calls = mount()
    await upload()
    await screen.findByTestId('column-rows')

    await userEvent.selectOptions(screen.getByLabelText('Roster field for t_shirt'), 'Team')
    expect(calls.preview.filter((c) => c.includes('{'))).toContain('{"3":"Team"}')
  })

  it('never applies a side filter here, so a club column cannot empty the import', async () => {
    const calls = mount()
    await upload()
    await screen.findByTestId('column-rows')
    expect(calls.preview[0]).toContain('allSides=true')
  })

  it('counts what would happen, with the board’s four numbers', async () => {
    mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))

    const counts = await screen.findByTestId('check-counts')
    expect(counts).toHaveTextContent('6new players')
    expect(counts).toHaveTextContent('31updates and merged repeats')
    expect(counts).toHaveTextContent('2callsigns to fix: imported, marked')
    expect(counts).toHaveTextContent('1error: not imported')
  })

  it('names rows by their number in the leader’s own file', async () => {
    mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))

    const rows = await screen.findByTestId('check-rows')
    expect(within(rows).getByText('18')).toBeInTheDocument()
    expect(within(rows).getByText('33')).toBeInTheDocument()
    /* NO ROW NUMBER MAY EXCEED THE FILE. "row 207 of 176" is the fault this screen was asked to
     * end, so every number on it is checked against the row count, not just the two above. */
    const numbers = within(rows).getAllByRole('cell')
      .map((c) => Number(c.textContent))
      .filter((n) => Number.isInteger(n) && n > 0)
    expect(numbers.length).toBeGreaterThan(0)
    for (const n of numbers) expect(n).toBeLessThanOrEqual(PREVIEW.summary.sourceRowCount)
  })

  it('keeps a player whose callsign is taken, and says who has it', async () => {
    mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))

    const rows = await screen.findByTestId('check-rows')
    expect(within(rows).getByText(/VIPER is Dana Ruiz/)).toBeInTheDocument()
    expect(within(rows).getByText(/Tracking cannot store/)).toBeInTheDocument()
  })

  it('puts the row with nothing to keep under Errors, and says it is skipped', async () => {
    mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))

    expect(screen.getByText('1 row with an error is skipped')).toBeInTheDocument()
    await userEvent.click(screen.getByTestId('check-tab-errors'))
    const rows = await screen.findByTestId('check-rows')
    expect(within(rows).getByText(/no name and no email/)).toBeInTheDocument()
  })

  it('leaves the email box unticked, and emails nobody unless it is ticked', async () => {
    const calls = mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))

    const box = within(await screen.findByTestId('email-now')).getByRole('checkbox')
    expect(box).not.toBeChecked()

    await userEvent.click(screen.getByRole('button', { name: 'Add 6, update 31' }))
    expect(calls.commit).toHaveLength(1)
    expect(calls.commit[0]).not.toContain('email=true')
    expect(await screen.findByTestId('import-done')).toHaveTextContent('Nobody was emailed')
  })

  it('asks the server to email when the box is ticked', async () => {
    const calls = mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))
    await userEvent.click(within(await screen.findByTestId('email-now')).getByRole('checkbox'))
    await userEvent.click(screen.getByRole('button', { name: 'Add 6, update 31' }))
    expect(calls.commit[0]).toContain('email=true')
  })
  it('shows each claim link after the import, with copy one, copy all and download (#1228)', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    const createObjectURL = vi.fn(() => 'blob:x')
    Object.defineProperty(URL, 'createObjectURL', { value: createObjectURL, configurable: true })
    Object.defineProperty(URL, 'revokeObjectURL', { value: vi.fn(), configurable: true })

    mount(PREVIEW, [{ name: 'Dana Ruiz', token: 'tokA' }, { name: 'Omar Haddad', token: 'tokB' }])
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))
    await userEvent.click(screen.getByRole('button', { name: 'Add 6, update 31' }))

    const box = await screen.findByTestId('claim-links')
    expect(within(box).getByText(/\/plan\/claim\/tokA/)).toBeInTheDocument()
    expect(within(box).getByText(/\/plan\/claim\/tokB/)).toBeInTheDocument()

    await userEvent.click(within(box).getByRole('button', { name: 'Copy the link for Omar Haddad' }))
    expect(writeText).toHaveBeenLastCalledWith(expect.stringMatching(/\/plan\/claim\/tokB$/))

    await userEvent.click(within(box).getByRole('button', { name: /Copy all/ }))
    const all = String(writeText.mock.calls.at(-1)?.[0])
    expect(all).toContain('Dana Ruiz\t')
    expect(all).toContain('/plan/claim/tokA')
    expect(all).toContain('/plan/claim/tokB')

    await userEvent.click(within(box).getByRole('button', { name: /Download/ }))
    expect(createObjectURL).toHaveBeenCalledTimes(1)
  })

  it('shows no claim link box when the import made no places to claim', async () => {
    mount()
    await upload()
    await userEvent.click(await screen.findByRole('button', { name: 'Check 40 rows' }))
    await userEvent.click(screen.getByRole('button', { name: 'Add 6, update 31' }))
    await screen.findByTestId('import-done')
    expect(screen.queryByTestId('claim-links')).not.toBeInTheDocument()
  })
})
