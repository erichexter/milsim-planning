import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { BriefingSection } from '@/lib/api'

/** The Briefing as a player reads it, boards B02 and B03 (#1024). */

const BASE = '/plan/api/plans/p1/info-sections'
const PLAYER = { ...DEFAULT_OVERVIEW, myRole: 'player' }

const sec = (id: string, title: string, over: Partial<BriefingSection> = {}): BriefingSection => ({
  id, factionPlanId: 'p1', title, bodyMarkdown: `${title} text.`, order: 0, attachments: [],
  audience: 'everyone', inTracking: false, publishedAt: '2026-12-01T10:00:00Z', publishedBy: 'BARON',
  hasUnpublishedChanges: false, lock: null, ...over,
})

const SITUATION = sec('s1', 'Situation')
const MISSION = sec('s2', 'Mission (OPORD)', { publishedAt: '2026-12-03T10:00:00Z' })
const SCHEDULE = sec('s3', 'Schedule', { publishedAt: '2026-12-05T10:00:00Z' })

function fake(list: BriefingSection[], lastSeenAt: string | null) {
  const marked: number[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
    'GET /plan/api/account': () => json(ACCOUNT),
    [`GET ${BASE}?view=published`]: () => json(list),
    // The plain list is the EDITOR's: it holds a staff member's draft. The reader must never ask for it.
    [`GET ${BASE}`]: () => { throw new Error('The reader must ask for ?view=published, not the editor list') },
    [`GET ${BASE}/visit`]: () => json({ lastSeenAt }),
    [`POST ${BASE}/visit`]: () => { marked.push(Date.now()); return json({ lastSeenAt: '2026-12-07T00:00:00Z' }) },
    [`GET ${BASE}/s2/attachments/a1/download-url`]: () => json({ downloadUrl: '/plan/api/plans/p1/info-sections/s2/attachments/a1/file' }),
  }))
  return { marked }
}

const view = async (list: BriefingSection[], lastSeenAt: string | null, overview: object = PLAYER, path = '/plans/p1/briefing') => {
  const api = fake(list, lastSeenAt)
  renderAt(path, { overview })
  await screen.findByRole('heading', { name: 'Briefing', level: 1 })
  await screen.findAllByTestId('briefing-section')
  return api
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('Briefing player view (B02, B03)', () => {
  it('a player gets the reader, not the editor', async () => {
    await view([SITUATION], null)
    expect(screen.getByTestId('briefing-reader')).toBeInTheDocument()
    expect(screen.queryByTestId('briefing-editor')).toBeNull()
    expect(screen.queryByRole('link', { name: /Edit briefing/ })).toBeNull()
  })

  it('marks a section changed with the word "changed" when it was published after the last visit', async () => {
    await view([SITUATION, MISSION, SCHEDULE], '2026-12-02T00:00:00Z')
    const by = (t: string) => screen.getAllByTestId('briefing-section').find((s) => within(s).queryByRole('heading', { name: new RegExp(t) }))!
    expect(by('Mission').getAttribute('data-changed')).toBe('true')
    expect(by('Schedule').getAttribute('data-changed')).toBe('true')
    // The control: a section published before the visit is not marked.
    expect(by('Situation').getAttribute('data-changed')).toBe('false')
    expect(within(by('Mission')).getByText(/Changed/)).toBeInTheDocument()
    expect(within(by('Situation')).queryByText(/Changed/)).toBeNull()
    expect(screen.getByTestId('briefing-sub')).toHaveTextContent('2 sections changed since your last visit')
    // The contents list carries the word too, not only a dot.
    const toc = screen.getByRole('navigation', { name: 'Contents' })
    expect(within(toc).getAllByText('changed')).toHaveLength(2)
  })

  it('marks nothing on a first visit, and says nothing about changes', async () => {
    await view([SITUATION, MISSION], null)
    for (const s of screen.getAllByTestId('briefing-section')) expect(s.getAttribute('data-changed')).toBe('false')
    expect(screen.getByTestId('briefing-sub')).not.toHaveTextContent('changed')
  })

  it('records the visit once, after the markers are drawn', async () => {
    const { marked } = await view([SITUATION, MISSION], '2026-12-02T00:00:00Z')
    await waitFor(() => expect(marked).toHaveLength(1))
    // The markers stay on this page after the record call: they clear on the next visit.
    expect(screen.getAllByTestId('briefing-section').filter((s) => s.getAttribute('data-changed') === 'true')).toHaveLength(1)
  })

  it('draws exactly the sections the API sends: a leaders-only section the API withheld is nowhere on the page', async () => {
    // The API returns no annex to a plain player (BriefingEditorTests). The page must not invent one.
    await view([SITUATION, MISSION], null)
    expect(screen.queryByText("Leaders' annex")).toBeNull()
    expect(screen.queryByText('Leaders only')).toBeNull()
  })

  it('labels a leaders-only section that a squad leader was sent', async () => {
    await view([SITUATION, sec('s9', "Leaders' annex", { audience: 'leaders' })], null, { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' })
    expect(screen.getByText('Leaders only')).toBeInTheDocument()
  })

  it('shows a published-only view: a draft the API sent to staff is not drawn', async () => {
    await view([SITUATION, sec('d1', 'Half-written', { publishedAt: null })], null, DEFAULT_OVERVIEW, '/plans/p1/briefing/read')
    expect(screen.queryByText('Half-written')).toBeNull()
    expect(screen.getByRole('link', { name: /Edit briefing/ })).toBeInTheDocument()
  })

  it('folds a section on a phone: the toggle opens and closes it', async () => {
    await view([SITUATION, MISSION], '2026-12-02T00:00:00Z')
    const toggle = screen.getByRole('button', { name: /Situation/ })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(toggle)
    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    // The first changed section starts open, as on board B03.
    expect(screen.getByRole('button', { name: /Mission/ })).toHaveAttribute('aria-expanded', 'true')
  })

  it('opens an attachment through its download URL', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null)
    await view([sec('s2', 'Mission (OPORD)', { attachments: [{ id: 'a1', infoSectionId: 's2', friendlyName: 'Scoring-sheet.pdf', contentType: 'application/pdf', fileSizeBytes: 225280 }] })], null)
    expect(screen.getByText(/Scoring-sheet\.pdf · 220 KB/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Open Scoring-sheet.pdf' }))
    await waitFor(() => expect(open).toHaveBeenCalledWith('/plan/api/plans/p1/info-sections/s2/attachments/a1/file', '_blank', 'noopener,noreferrer'))
  })

  it('says so when nothing is published yet', async () => {
    fake([], null)
    renderAt('/plans/p1/briefing', { overview: PLAYER })
    expect(await screen.findByText('Your leaders have not published the briefing yet.')).toBeInTheDocument()
  })
})
