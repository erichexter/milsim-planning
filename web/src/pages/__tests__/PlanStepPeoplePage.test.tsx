import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { ImportPreview } from '@/lib/importApi'

const PLAN = {
  id: 'p1',
  eventName: 'OP: KESTREL RIDGE',
  sideName: 'Task Force Raven',
  shortName: 'Raven',
}

/** A ticket export preview: one order with three attendee tickets, one of them with no address. */
const TICKETS: ImportPreview = {
  sourceKind: 'TicketExport',
  fileName: 'kestrel-ridge-tickets.csv',
  fatalMessage: null,
  isFatal: false,
  alreadyOnList: [],
  columns: [
    { index: 0, sourceColumn: 'Order #', field: 'TicketNumber', confidence: 'High', exampleValues: ['TK-10293'], isOverride: false, isLocked: false },
    { index: 1, sourceColumn: 'Attendee Name', field: 'Name', confidence: 'High', exampleValues: ['Dana Ruiz'], isOverride: false, isLocked: false },
    { index: 2, sourceColumn: 'Team', field: 'Side', confidence: 'High', exampleValues: ['Raven'], isOverride: false, isLocked: false },
    { index: 3, sourceColumn: 'Card', field: 'DoNotImport', confidence: 'High', exampleValues: [], isOverride: false, isLocked: true },
  ],
  players: [
    { name: 'Dana Ruiz', email: 'dana.ruiz@example.com', callsign: null, discordName: null, team: 'Raven', ticketType: 'Weekend ticket', ticketNumber: '10293', phone: null, buyerEmail: 'dana.ruiz@example.com', sourceRows: [2], isPlaceToClaim: false, issues: [] },
    { name: 'Luis Ruiz', email: 'luis.r@example.com', callsign: null, discordName: null, team: 'Raven', ticketType: 'Weekend ticket', ticketNumber: '10293', phone: null, buyerEmail: 'dana.ruiz@example.com', sourceRows: [3], isPlaceToClaim: false, issues: [] },
    { name: 'Ana Ruiz', email: null, callsign: null, discordName: null, team: 'Raven', ticketType: 'Weekend ticket', ticketNumber: '10293', phone: null, buyerEmail: 'dana.ruiz@example.com', sourceRows: [4], isPlaceToClaim: true, issues: [] },
  ],
  issues: [],
  summary: {
    newPlayers: 3, updatesAndMergedRepeats: 0, callsignsToFix: 2, errors: 0,
    sourceRowCount: 300, afterSideFilter: 164, withEmail: 147, newWithEmail: 147, placesToClaim: 17,
  },
}

/** A Facebook paste: names only, one repeat. */
const PASTE: ImportPreview = {
  sourceKind: 'PastedNames',
  fileName: 'pasted.txt',
  fatalMessage: null,
  isFatal: false,
  alreadyOnList: [],
  columns: [],
  players: [
    { name: 'Dana Ruiz', email: null, callsign: null, discordName: null, team: null, ticketType: null, ticketNumber: null, phone: null, buyerEmail: null, sourceRows: [1], isPlaceToClaim: true, issues: [] },
    { name: 'Sam Patel', email: null, callsign: null, discordName: null, team: null, ticketType: null, ticketNumber: null, phone: null, buyerEmail: null, sourceRows: [4], isPlaceToClaim: true, issues: [] },
  ],
  issues: [{ kind: 'MergedRepeat', sourceRow: 9, message: 'Row 9 is the same person as row 1.', suggestion: null, stillImported: true }],
  summary: {
    newPlayers: 0, updatesAndMergedRepeats: 1, callsignsToFix: 0, errors: 0,
    sourceRowCount: 222, afterSideFilter: 222, withEmail: 0, newWithEmail: 0, placesToClaim: 2,
  },
}

const ROUTE = '/plans/p1/people'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

interface Calls {
  previewFile: RequestInit[]
  previewText: RequestInit[]
  commit: { url: string; init: RequestInit }[]
}

function mount(preview: ImportPreview = TICKETS) {
  const calls: Calls = { previewFile: [], previewText: [], commit: [] }
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    const method = (init?.method ?? 'GET').toUpperCase()
    if (url === '/plan/api/account') return json(ACCOUNT)
    if (url === '/plan/api/plans/p1') return json(PLAN)
    if (url.startsWith('/plan/api/plans/p1/import/preview-text')) {
      calls.previewText.push(init ?? {})
      return json(preview)
    }
    if (url.startsWith('/plan/api/plans/p1/import/preview')) {
      calls.previewFile.push(init ?? {})
      return json(preview)
    }
    if (url.startsWith('/plan/api/plans/p1/import/commit')) {
      calls.commit.push({ url, init: init ?? {} })
      return json({ added: 3, updated: 0, placesToClaim: 1, links: [], emailed: 0 })
    }
    throw new Error(`Unexpected fetch: ${method} ${url}`)
  })
  renderAt(ROUTE)
  return calls
}

const FILE = () => new File(['Order #,Attendee Name\n'], 'kestrel-ridge-tickets.csv', { type: 'text/csv' })

describe('Bring your people, step 3 of Plan my side (#1001)', () => {
  it('offers the ticket export first and starts on it', async () => {
    mount()
    const group = await screen.findByRole('radiogroup')
    const options = within(group).getAllByRole('radio')
    expect(options[0]).toHaveTextContent('Ticket export')
    expect(options[0]).toHaveAttribute('aria-checked', 'true')
    expect(options.map((o) => o.textContent)).toHaveLength(4)
    expect(options[1]).toHaveTextContent('Paste names')
    expect(options[2]).toHaveTextContent('Google Form')
    expect(options[3]).toHaveTextContent('Discord')
  })

  it('shows an example of what each option wants before anything is chosen', async () => {
    mount()
    expect(await screen.findByText(/Order #, Buyer Name/)).toBeInTheDocument()

    await userEvent.click(screen.getByTestId('source-paste'))
    expect(await screen.findByText(/Going · 2 mutual friends/)).toBeInTheDocument()

    await userEvent.click(screen.getByTestId('source-form'))
    expect(await screen.findByText(/Timestamp, Email Address/)).toBeInTheDocument()

    await userEvent.click(screen.getByTestId('source-discord'))
    expect(await screen.findByText(/dana\.ruiz/)).toBeInTheDocument()
  })

  it('reads an uploaded ticket export and counts what it would import', async () => {
    mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    const counts = await screen.findByTestId('people-counts')
    expect(counts).toHaveTextContent('164 Raven rows → 3 players')
    expect(counts).toHaveTextContent('147 with their own email')
    expect(counts).toHaveTextContent('17 with no attendee email become places to claim')
    expect(counts).toHaveTextContent('2 callsigns to pick later')
  })

  it('keeps one order with three tickets as three players, not one buyer', async () => {
    mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    const card = await screen.findByTestId('buyer-example')
    expect(card).toHaveTextContent('One buyer, 3 tickets → 3 players')
    expect(within(card).getByText('Dana Ruiz')).toBeInTheDocument()
    expect(within(card).getByText('Luis Ruiz')).toBeInTheDocument()
    expect(within(card).getByText('no attendee email · place to claim')).toBeInTheDocument()
  })

  it('never shows a locked column’s values, and says it is not stored', async () => {
    mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    const matched = await screen.findByTestId('columns-matched')
    expect(within(matched).getByText('Card')).toBeInTheDocument()
    expect(within(matched).getByText('→ Ignored, never stored')).toBeInTheDocument()
  })

  it('shows the side filter and can turn it off', async () => {
    mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    const banner = await screen.findByTestId('side-filter')
    expect(banner).toHaveTextContent('Import only rows where Team = Raven · 164 of 300 rows')

    await userEvent.click(within(banner).getByRole('button', { name: 'Change' }))
    expect(await screen.findByTestId('side-filter')).toHaveTextContent('Importing every row · 300 rows')
  })

  it('leaves the email box unticked and emails nobody when it is not ticked', async () => {
    const calls = mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    const box = within(await screen.findByTestId('email-now')).getByRole('checkbox')
    expect(box).not.toBeChecked()

    await userEvent.click(screen.getByRole('button', { name: 'Create Raven' }))
    expect(calls.commit).toHaveLength(1)
    expect(calls.commit[0].url).not.toContain('email=true')
  })

  it('asks the server to email only when the box is ticked', async () => {
    const calls = mount()
    await screen.findByTestId('plan-step-people')
    await userEvent.upload(screen.getByLabelText('Ticket export file'), FILE())

    await userEvent.click(within(await screen.findByTestId('email-now')).getByRole('checkbox'))
    await userEvent.click(screen.getByRole('button', { name: 'Create Raven' }))
    expect(calls.commit).toHaveLength(1)
    expect(calls.commit[0].url).toContain('email=true')
  })

  it('reads a pasted list and says what it kept and what it dropped', async () => {
    mount(PASTE)
    await screen.findByTestId('plan-step-people')
    await userEvent.click(screen.getByTestId('source-paste'))
    await userEvent.type(screen.getByLabelText(/Going/), 'Dana Ruiz\nGoing\nMessage\nSam Patel')

    const kept = await screen.findByTestId('kept-names')
    expect(within(kept).getByText('Dana Ruiz')).toBeInTheDocument()
    expect(within(kept).getByText('Sam Patel')).toBeInTheDocument()
    expect(kept).toHaveTextContent('Removed: "Going", "Message"')

    const counts = await screen.findByTestId('people-counts')
    // Four lines typed, two of them names: the paste reader threw the other two away.
    expect(counts).toHaveTextContent('4 lines → 2 names')
    expect(counts).toHaveTextContent('2 places on Raven, one per name')
    expect(counts).toHaveTextContent('1 name appears twice')
  })
})

/* C03d (#1147): the same list pasted again. Sam Patel is already an open place on Raven. */
const REPEAT: ImportPreview = { ...PASTE, alreadyOnList: ['Sam Patel'] }

describe('Names already on the list (#1147, board C03d)', () => {
  async function pasteAgain(preview: ImportPreview) {
    const calls = mount(preview)
    await screen.findByTestId('plan-step-people')
    await userEvent.click(screen.getByTestId('source-paste'))
    await userEvent.type(screen.getByLabelText(/Going/), 'Dana Ruiz\nSam Patel')
    return calls
  }

  it('lists the matching names, starts on Skip these, and asks the server to skip them', async () => {
    const calls = await pasteAgain(REPEAT)

    const ask = await screen.findByTestId('already-on-list')
    expect(ask).toHaveTextContent('1 name is already on the list')
    expect(within(ask).getByTestId('already-on-list-names')).toHaveTextContent('Sam Patel')
    expect(within(ask).getByRole('radio', { name: /Skip these/ })).toHaveAttribute('aria-checked', 'true')
    expect(within(ask).getByRole('radio', { name: /Add them anyway/ })).toHaveAttribute('aria-checked', 'false')
    expect(screen.getByTestId('people-counts')).toHaveTextContent('1 new place on Raven')

    await userEvent.click(screen.getByRole('button', { name: 'Create Raven' }))
    expect(calls.commit).toHaveLength(1)
    expect(calls.commit[0].url).not.toContain('addAlreadyListed')
  })

  it('adds them anyway only when the leader picks it', async () => {
    const calls = await pasteAgain(REPEAT)

    await userEvent.click(within(await screen.findByTestId('already-on-list')).getByRole('radio', { name: /Add them anyway/ }))
    expect(screen.getByTestId('people-counts')).toHaveTextContent('2 new places on Raven')

    await userEvent.click(screen.getByRole('button', { name: 'Create Raven' }))
    expect(calls.commit).toHaveLength(1)
    expect(calls.commit[0].url).toContain('addAlreadyListed=true')
  })

  it('asks nothing when no name is already on the list', async () => {
    // Control: the same paste with no match shows no question.
    await pasteAgain(PASTE)
    await screen.findByTestId('people-counts')
    expect(screen.queryByTestId('already-on-list')).not.toBeInTheDocument()
  })
})
