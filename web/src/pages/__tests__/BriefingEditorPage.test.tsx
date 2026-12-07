import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { BriefingSection } from '@/lib/api'

/**
 * The Briefing editor, board B01 (#1023), against a small stateful fake of the sections API. It keeps
 * a log of every request, so a test can say what the page SENT, not only what it drew.
 */

const BASE = '/plan/api/plans/p1/info-sections'

const sec = (id: string, title: string, over: Partial<BriefingSection> = {}): BriefingSection => ({
  id, factionPlanId: 'p1', title, bodyMarkdown: `${title} text.`, order: 0, attachments: [],
  audience: 'everyone', inTracking: false, publishedAt: '2026-12-03T10:00:00Z', publishedBy: 'ATLAS',
  hasUnpublishedChanges: false, lock: null, ...over,
})

const SITUATION = sec('s1', 'Situation')
const MISSION = sec('s2', 'Mission (OPORD)')
const SCHEDULE = sec('s3', 'Schedule')

type Sent = { method: string; path: string; body: unknown }

function fakeApi(initial: BriefingSection[], opts: { lockRefused?: boolean } = {}) {
  let list = initial.map((s) => ({ ...s, attachments: [...s.attachments] }))
  const sent: Sent[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const method = (init?.method ?? 'GET').toUpperCase()
    const path = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    const body = typeof init?.body === 'string' ? JSON.parse(init.body) : init?.body
    sent.push({ method, path, body })
    const rel = path.startsWith(BASE) ? path.slice(BASE.length) : null
    if (method === 'GET' && path === '/plan/api/account') return json(ACCOUNT)
    if (rel === '' && method === 'GET') return json(list)
    if (rel === '/visit') return json({ lastSeenAt: null })
    if (rel === '/outline') {
      list = ['Situation', 'Mission (OPORD)', 'Schedule', 'What to bring', 'Rules'].map((t, i) => sec(`o${i}`, t, { publishedAt: null, publishedBy: null }))
      return json(list, 201)
    }
    if (rel === '' && method === 'POST') {
      const made = sec('new1', (body as { title: string }).title, { publishedAt: null, publishedBy: null })
      list = [...list, made]
      return json(made, 201)
    }
    if (rel === '/reorder') { list = (body as { orderedIds: string[] }).orderedIds.map((id) => list.find((s) => s.id === id)!); return new Response(null, { status: 204 }) }
    if (path.startsWith('/plan/api/plans/p1/files/')) return new Response(null, { status: 200 })
    const m = rel?.match(/^\/([^/]+)(\/.*)?$/)
    if (!m) throw new Error(`Unexpected fetch: ${method} ${path}`)
    const [, id, tail = ''] = m
    const at = list.findIndex((s) => s.id === id)
    if (tail === '/lock' && method === 'POST')
      return opts.lockRefused ? json({ error: 'ATLAS has this section open.', reason: 'sectionLocked' }, 409) : json({ name: 'Chris', at: '2026-12-06T10:00:00Z', mine: true })
    if (tail === '/lock' && method === 'DELETE') return new Response(null, { status: 204 })
    if (tail === '' && method === 'PUT') {
      const b = body as { title: string; bodyMarkdown: string; audience: BriefingSection['audience']; inTracking: boolean }
      list[at] = { ...list[at], title: b.title, bodyMarkdown: b.bodyMarkdown.replace(/<[^>]*>/g, ''), audience: b.audience, inTracking: b.inTracking, hasUnpublishedChanges: true }
      return new Response(null, { status: 204 })
    }
    if (tail === '/publish') { list[at] = { ...list[at], publishedAt: '2026-12-06T12:00:00Z', publishedBy: 'Chris', hasUnpublishedChanges: false }; return json(list[at]) }
    if (tail === '' && method === 'DELETE') { list = list.filter((s) => s.id !== id); return new Response(null, { status: 204 }) }
    if (tail === '/attachments/upload-url') return json({ presignedPutUrl: `/plan/api/plans/p1/files/${id}/k1/map.png`, r2Key: 'k1' })
    if (tail === '/attachments/confirm') {
      const b = body as { friendlyName: string; contentType: string; fileSizeBytes: number }
      list[at].attachments.push({ id: 'a1', infoSectionId: id, friendlyName: b.friendlyName, contentType: b.contentType, fileSizeBytes: b.fileSizeBytes })
      return json(list[at].attachments[0], 201)
    }
    if (tail.startsWith('/attachments/') && method === 'DELETE') { list[at].attachments = []; return new Response(null, { status: 204 }) }
    throw new Error(`Unexpected fetch: ${method} ${path}`)
  })
  const to = (method: string, suffix: string) => sent.filter((s) => s.method === method && s.path === `${BASE}${suffix}`)
  return { sent, to }
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})
afterEach(() => vi.useRealTimers())

const open = async (list: BriefingSection[], opts?: { lockRefused?: boolean }) => {
  const api = fakeApi(list, opts)
  const view = renderAt('/plans/p1/briefing')
  await screen.findByRole('heading', { name: 'Briefing', level: 1 })
  return { ...api, ...view }
}

describe('Briefing editor (B01)', () => {
  it('shows the empty state and "Add the outline" makes the five starter sections', async () => {
    const { to } = await open([])
    expect(await screen.findByText('No briefing sections yet')).toBeInTheDocument()
    expect(screen.getByText(/Start with the outline: Situation, Mission, Schedule, What to bring, Rules\./)).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Add the outline' }))
    expect(to('POST', '/outline')).toHaveLength(1)
    const list = await screen.findByRole('complementary', { name: 'Sections' }).catch(() => screen.getByLabelText('Sections'))
    for (const t of ['Situation', 'Mission (OPORD)', 'Schedule', 'What to bring', 'Rules']) expect(within(list).getByText(t)).toBeInTheDocument()
    // Fresh from the outline they are drafts, and the page says so.
    expect(within(list).getAllByText('Draft')).toHaveLength(5)
    expect(screen.queryByText('No briefing sections yet')).toBeNull()
  })

  it('opens the first section, takes its lock, and gives the lock back when the page closes', async () => {
    const { to, unmount } = await open([SITUATION, MISSION])
    expect(await screen.findByLabelText('Section title')).toHaveValue('Situation')
    await waitFor(() => expect(to('POST', '/s1/lock')).toHaveLength(1))
    expect(to('DELETE', '/s1/lock')).toHaveLength(0)
    unmount()
    await waitFor(() => expect(to('DELETE', '/s1/lock')).toHaveLength(1))
  })

  it('keeps the lock alive while the section stays open', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const { to } = await open([SITUATION])
    await waitFor(() => expect(to('POST', '/s1/lock')).toHaveLength(1))
    await vi.advanceTimersByTimeAsync(4 * 60_000 + 100)
    await waitFor(() => expect(to('POST', '/s1/lock').length).toBeGreaterThanOrEqual(2))
  })

  it('"Save draft" sends the draft and does not publish; "Publish changes" saves, then publishes', async () => {
    const { sent, to } = await open([SITUATION])
    const title = await screen.findByLabelText('Section title')
    await userEvent.clear(title)
    await userEvent.type(title, 'Situation v2')
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    await waitFor(() => expect(to('PUT', '/s1')).toHaveLength(1))
    expect(to('PUT', '/s1')[0].body).toMatchObject({ title: 'Situation v2', bodyMarkdown: 'Situation text.', audience: 'everyone', inTracking: false })
    expect(to('POST', '/s1/publish')).toHaveLength(0)
    expect(await screen.findByText('Saved, not published')).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText('Section title'), '!')
    await userEvent.click(screen.getByRole('button', { name: 'Publish changes' }))
    await waitFor(() => expect(to('POST', '/s1/publish')).toHaveLength(1))
    const order = sent.filter((s) => (s.method === 'PUT' && s.path === `${BASE}/s1`) || s.path === `${BASE}/s1/publish`).map((s) => s.method)
    expect(order).toEqual(['PUT', 'PUT', 'POST'])
    expect(await screen.findByText('Published')).toBeInTheDocument()
  })

  it('after a save the page shows what the server kept: stripped HTML is not "unsaved changes" for ever', async () => {
    // The real server strips raw HTML on save, so the saved text differs from what was typed.
    await open([sec('s1', 'Rules', { publishedAt: null, publishedBy: null })])
    const body = await screen.findByLabelText('Section text')
    await userEvent.clear(body)
    await userEvent.type(body, 'Safe <b>bold</b> text')
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    await waitFor(() => expect(screen.queryByText('Unsaved changes')).toBeNull())
    expect(screen.getByLabelText('Section text')).toHaveValue('Safe bold text')
    expect(screen.getByRole('button', { name: 'Save draft' })).toBeDisabled()
  })

  it('co-leaders-only turns Tracking off and locks it, and everyone or leaders frees it again', async () => {
    const { to } = await open([sec('s1', 'Rules', { inTracking: true })])
    const toggle = await screen.findByRole('switch', { name: /In the Event briefing/ })
    expect(toggle).toBeChecked()
    expect(toggle).toBeEnabled()

    await userEvent.click(screen.getByRole('radio', { name: 'Co-leaders only (never sent)' }))
    expect(toggle).not.toBeChecked()
    expect(toggle).toBeDisabled()
    expect(screen.getByText(/Off and locked for co-leaders-only sections/)).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    await waitFor(() => expect(to('PUT', '/s1')).toHaveLength(1))
    expect(to('PUT', '/s1')[0].body).toMatchObject({ audience: 'coLeaders', inTracking: false })

    await userEvent.click(screen.getByRole('radio', { name: 'Leaders only' }))
    expect(toggle).toBeEnabled()
  })

  it('shows a section somebody else has open as read-only, with their name', async () => {
    const { to } = await open([sec('s1', 'Schedule', { lock: { name: 'ATLAS', at: '2026-12-06T10:00:00Z', mine: false } })])
    expect(await screen.findByText(/ATLAS has this section open/)).toBeInTheDocument()
    expect(screen.getByLabelText('Section title')).toBeDisabled()
    expect(screen.getByLabelText('Section text')).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Publish changes' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Save draft' })).toBeDisabled()
    expect(screen.getByLabelText("Open in ATLAS's browser")).toBeInTheDocument()
    expect(to('PUT', '/s1')).toHaveLength(0)
  })

  it('treats a refused lock as read-only even when the list had not caught up', async () => {
    await open([SITUATION], { lockRefused: true })
    await waitFor(() => expect(screen.getByLabelText('Section text')).toBeDisabled())
    expect(screen.getByRole('button', { name: 'Publish changes' })).toBeDisabled()
  })

  it('lets the editor type when nobody else has the section (control for the two tests above)', async () => {
    await open([SITUATION])
    await waitFor(() => expect(screen.getByLabelText('Section text')).toBeEnabled())
    expect(screen.getByRole('button', { name: 'Publish changes' })).toBeEnabled()
    expect(screen.queryByText(/has this section open/)).toBeNull()
  })

  it('previews the text as the readers will see it, and shows raw HTML as plain text', async () => {
    await open([sec('s1', 'Mission', { bodyMarkdown: '## Scoring\n- **HAMMER**: 10 points\n<script>alert(1)</script>' })])
    await screen.findByLabelText('Section text')
    await userEvent.click(screen.getByRole('button', { name: 'Preview' }))
    const preview = screen.getByLabelText('Preview')
    expect(within(preview).getByRole('heading', { name: 'Scoring' })).toBeInTheDocument()
    expect(preview.querySelector('li strong')?.textContent).toBe('HAMMER')
    expect(preview.querySelector('script')).toBeNull()
    expect(preview.textContent).toContain('<script>alert(1)</script>')
  })

  it('refuses to open another section while this one has unsaved text', async () => {
    await open([SITUATION, MISSION])
    const text = await screen.findByLabelText('Section text')
    await userEvent.type(text, ' more')
    await userEvent.click(screen.getByRole('button', { name: /^Mission \(OPORD\)/ }))
    expect(screen.getByText(/Save a draft or publish this section before you open another/)).toBeInTheDocument()
    expect(screen.getByLabelText('Section title')).toHaveValue('Situation')
    // Control: after saving, the other section opens.
    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save draft' })).toBeDisabled())
    await userEvent.click(screen.getByRole('button', { name: /^Mission \(OPORD\)/ }))
    await waitFor(() => expect(screen.getByLabelText('Section title')).toHaveValue('Mission (OPORD)'))
  })

  it('moves a section down with the arrow and saves the new order', async () => {
    const { to } = await open([SITUATION, MISSION, SCHEDULE])
    await screen.findByLabelText('Section title')
    await userEvent.click(screen.getByRole('button', { name: 'Move Situation down' }))
    await waitFor(() => expect(to('PATCH', '/reorder')).toHaveLength(1))
    expect(to('PATCH', '/reorder')[0].body).toEqual({ orderedIds: ['s2', 's1', 's3'] })
    // The first row cannot move up and the last cannot move down.
    expect(screen.getByRole('button', { name: 'Move Mission (OPORD) up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Schedule down' })).toBeDisabled()
  })

  it('uploads a file in three steps, and refuses one over 25 MB before sending anything', async () => {
    const { to, sent } = await open([SITUATION])
    await screen.findByLabelText('Section title')
    const input = screen.getByLabelText('Choose a file') as HTMLInputElement

    const big = new File(['x'], 'huge.pdf', { type: 'application/pdf' })
    Object.defineProperty(big, 'size', { value: 25 * 1024 * 1024 + 1 })
    await userEvent.upload(input, big, { applyAccept: false })
    expect(await screen.findByText('huge.pdf is over 25 MB. Use a smaller file.')).toBeInTheDocument()
    expect(to('POST', '/s1/attachments/upload-url')).toHaveLength(0)

    await userEvent.upload(input, new File([new Uint8Array(2048)], 'map.png', { type: 'image/png' }))
    await waitFor(() => expect(to('POST', '/s1/attachments/confirm')).toHaveLength(1))
    expect(to('POST', '/s1/attachments/upload-url')[0].body).toMatchObject({ fileName: 'map.png', contentType: 'image/png', fileSizeBytes: 2048 })
    const steps = sent.filter((s) => s.path.includes('/attachments/') || s.path.includes('/files/')).map((s) => `${s.method} ${s.path.split('/').pop()}`)
    expect(steps).toEqual(['POST upload-url', 'PUT map.png', 'POST confirm'])
    expect(await screen.findByText('map.png · 2 KB')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Remove map.png' }))
    await waitFor(() => expect(sent.some((s) => s.method === 'DELETE' && s.path === `${BASE}/s1/attachments/a1`)).toBe(true))
    await waitFor(() => expect(screen.queryByText('map.png · 2 KB')).toBeNull())
  })

  it('asks before it deletes a section', async () => {
    const { sent } = await open([SITUATION, MISSION])
    await screen.findByLabelText('Section title')
    await userEvent.click(screen.getByRole('button', { name: 'Delete this section' }))
    expect(sent.some((s) => s.method === 'DELETE' && s.path === `${BASE}/s1`)).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: 'Keep it' }))
    expect(screen.getByRole('button', { name: 'Delete this section' })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Delete this section' }))
    await userEvent.click(screen.getByRole('button', { name: 'Delete it' }))
    await waitFor(() => expect(sent.some((s) => s.method === 'DELETE' && s.path === `${BASE}/s1`)).toBe(true))
    await waitFor(() => expect(screen.getByLabelText('Section title')).toHaveValue('Mission (OPORD)'))
  })

  it('is for staff: a player gets the reader (B02), never the editor, and takes no lock', async () => {
    const api = fakeApi([SITUATION])
    renderAt('/plans/p1/briefing', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player' } })
    expect(await screen.findByTestId('briefing-reader')).toBeInTheDocument()
    expect(screen.queryByLabelText('Section title')).toBeNull()
    expect(api.sent.filter((r) => r.path.endsWith('/lock'))).toHaveLength(0)
  })
})
