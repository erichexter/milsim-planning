import { useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, Bold, Eye, File as FileIcon, Heading, Link2, List, Lock, Plus } from 'lucide-react'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { LeaveDialog } from '@/components/UnsavedChanges'
import { usePlan } from '@/hooks/usePlan'
import { useUnsavedChanges } from '@/hooks/useUnsavedChanges'
import {
  ApiError, NetworkError, del, get, patch, post, put,
  type BriefingAttachment, type BriefingAudience, type BriefingSection,
} from '@/lib/api'
import { Markdown } from '@/lib/markdown'
import { readSession } from '@/lib/session'
import { cn } from '@/lib/utils'

/**
 * The Briefing editor, board B01 (#1023): staff write the side's briefing here, and players read the
 * last PUBLISHED version of it.
 *
 * <b>Draft and published.</b> Save draft keeps the text for staff only. Publish changes sends it to the
 * readers. A player never sees a half-written OPORD, which is the point of the two buttons.
 *
 * <b>The lock.</b> Opening a section takes its lock, so two leaders cannot overwrite each other. The lock
 * is kept alive while the section is open and let go when it is not. A section somebody else has open is
 * read-only here, with their name, and it frees after ten idle minutes (the server decides, not this page).
 *
 * <b>What the board shows that this page leaves out</b>, and why: "Preview as…", "History" and "Email the
 * readers" need services that do not exist yet, so the controls are not drawn rather than drawn dead. Drag
 * to reorder is the Up and Down buttons, which work on a phone.
 */

const MAX_FILE = 25 * 1024 * 1024
const HEARTBEAT_MS = 4 * 60_000
const POLL_MS = 30_000

type Form = { title: string; body: string; audience: BriefingAudience; inTracking: boolean }
const toForm = (s: BriefingSection): Form => ({ title: s.title, body: s.bodyMarkdown, audience: s.audience, inTracking: s.inTracking })

const errorText = (e: unknown, fallback: string) => (e instanceof ApiError || e instanceof NetworkError ? e.message : fallback)

const when = (iso: string) => new Date(iso).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
const kb = (n: number) => (n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)

export function BriefingEditorPage() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const qc = useQueryClient()
  const key = ['briefing', planId]
  const base = `/plans/${planId}/info-sections`
  const side = plan.facts.shortName

  const { data, isError } = useQuery({
    queryKey: key,
    queryFn: () => get<BriefingSection[]>(base),
    enabled: !!planId,
    // Somebody else's lock frees on its own; the poll is how this page notices.
    refetchInterval: POLL_MS,
  })

  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [form, setForm] = useState<Form | null>(null)
  const [formFor, setFormFor] = useState<string | null>(null)
  const [mode, setMode] = useState<'write' | 'preview'>('write')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<{ tone: 'error' | 'info'; text: string } | null>(null)
  const [refused, setRefused] = useState(false)
  const [retry, setRetry] = useState(0)
  const [armed, setArmed] = useState(false)
  const bodyRef = useRef<HTMLTextAreaElement>(null)
  const fileRef = useRef<HTMLInputElement>(null)

  const sections = data ?? []
  const sel = sections.find((s) => s.id === selectedId) ?? null

  // The first section opens by itself, so the editor is never an empty frame next to a full list.
  if (data && data.length > 0 && !sel) setSelectedId(data[0].id)

  // The form is filled when a section is OPENED, never on a refetch: the poll must not wipe what is being typed.
  if (sel && formFor !== sel.id) {
    setFormFor(sel.id)
    setForm(toForm(sel))
    setMode('write')
    setRefused(false)
    setMessage(null)
    setArmed(false)
  }

  const lockedByOther = !!sel && (refused || (!!sel.lock && !sel.lock.mine))
  const holder = sel?.lock && !sel.lock.mine ? sel.lock.name : 'someone else'

  const dirty = !!sel && !!form && !lockedByOther && JSON.stringify(form) !== JSON.stringify(toForm(sel))
  const blocker = useUnsavedChanges(dirty)

  // Take the section's lock when it opens, keep it while it stays open, give it back when it closes.
  useEffect(() => {
    if (!selectedId) return
    const lockUrl = `${base}/${selectedId}/lock`
    let held = false
    post(lockUrl)
      .then(() => {
        held = true
        setRefused(false)
        void qc.invalidateQueries({ queryKey: ['briefing', planId] })
      })
      .catch((e) => {
        if (e instanceof ApiError && e.status === 409) {
          setRefused(true)
          void qc.invalidateQueries({ queryKey: ['briefing', planId] })
        }
      })
    const beat = setInterval(() => {
      if (held) post(lockUrl).catch(() => {})
    }, HEARTBEAT_MS)
    return () => {
      clearInterval(beat)
      if (held) del(lockUrl).catch(() => {})
    }
  }, [selectedId, retry, base, planId, qc])

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">{inner}</main>
  if (isError) return frame(<Note tone="error">The briefing could not be loaded.</Note>)
  if (!data) return frame(<div className="h-40" aria-busy="true" aria-label="Loading the briefing" />)

  const setCache = (next: BriefingSection[]) => qc.setQueryData(key, next)
  const replace = (s: BriefingSection) => setCache(sections.map((x) => (x.id === s.id ? s : x)))
  const reload = async () => setCache(await get<BriefingSection[]>(base))

  async function run(work: () => Promise<void>, failure: string) {
    setBusy(true)
    setMessage(null)
    try {
      await work()
    } catch (e) {
      if (e instanceof ApiError && e.status === 409 && e.reason === 'sectionLocked') {
        setRefused(true)
        await reload().catch(() => {})
      }
      setMessage({ tone: 'error', text: errorText(e, failure) })
    } finally {
      setBusy(false)
    }
  }

  const switchTo = (id: string) => {
    if (id === selectedId) return
    if (dirty) {
      setMessage({ tone: 'info', text: 'Save a draft or publish this section before you open another.' })
      return
    }
    setSelectedId(id)
  }

  const addOutline = () =>
    run(async () => {
      const made = await post<BriefingSection[]>(`${base}/outline`)
      setCache(made)
      setSelectedId(made[0]?.id ?? null)
    }, 'The outline could not be added.')

  const addSection = () =>
    run(async () => {
      if (dirty) throw new ApiError(400, 'dirty', 'Save a draft or publish this section before you add another.')
      const made = await post<BriefingSection>(base, { title: 'New section', bodyMarkdown: '', audience: 'everyone', inTracking: false })
      setCache([...sections, made])
      setSelectedId(made.id)
    }, 'The section could not be added.')

  const move = (id: string, by: -1 | 1) =>
    run(async () => {
      const ids = sections.map((s) => s.id)
      const at = ids.indexOf(id)
      const to = at + by
      if (to < 0 || to >= ids.length) return
      ;[ids[at], ids[to]] = [ids[to], ids[at]]
      setCache(ids.map((i) => sections.find((s) => s.id === i)!))
      await patch(`${base}/reorder`, { orderedIds: ids })
    }, 'The order could not be saved.')

  const saveDraft = async () => {
    if (!sel || !form) return
    await put(`${base}/${sel.id}`, { title: form.title, bodyMarkdown: form.body, audience: form.audience, inTracking: form.inTracking })
    const fresh = await get<BriefingSection[]>(base)
    setCache(fresh)
    // The server strips raw HTML when it saves. Show what it kept, or the page reads as unsaved for ever.
    const saved = fresh.find((x) => x.id === sel.id)
    if (saved) setForm(toForm(saved))
  }

  const onSaveDraft = () => run(async () => { await saveDraft(); setMessage({ tone: 'info', text: 'Saved. Players still read the last published version.' }) }, 'The draft could not be saved.')

  const onPublish = () =>
    run(async () => {
      if (!sel) return
      if (dirty) await saveDraft()
      replace(await post<BriefingSection>(`${base}/${sel.id}/publish`))
      setMessage({ tone: 'info', text: 'Published. Players now read this version.' })
    }, 'The section could not be published.')

  const onRemoveSection = () =>
    run(async () => {
      if (!sel) return
      await del(`${base}/${sel.id}`)
      const rest = sections.filter((s) => s.id !== sel.id)
      setCache(rest)
      setFormFor(null)
      setSelectedId(rest[0]?.id ?? null)
    }, 'The section could not be deleted.')

  const onFile = (file: File | undefined) => {
    if (!file || !sel) return
    if (file.size > MAX_FILE) {
      setMessage({ tone: 'error', text: `${file.name} is over 25 MB. Use a smaller file.` })
      return
    }
    void run(async () => {
      const auth = { Authorization: `Bearer ${readSession()?.token ?? ''}` }
      const slot = await post<{ presignedPutUrl: string; r2Key: string }>(`${base}/${sel.id}/attachments/upload-url`, {
        fileName: file.name, contentType: file.type, fileSizeBytes: file.size,
      })
      const sent = await fetch(slot.presignedPutUrl, { method: 'PUT', headers: auth, body: file, credentials: 'omit' })
      if (!sent.ok) throw new Error('upload')
      await post<BriefingAttachment>(`${base}/${sel.id}/attachments/confirm`, {
        r2Key: slot.r2Key, friendlyName: file.name, contentType: file.type, fileSizeBytes: file.size,
      })
      await reload()
    }, `${file.name} could not be uploaded.`)
    if (fileRef.current) fileRef.current.value = ''
  }

  const onRemoveFile = (a: BriefingAttachment) =>
    run(async () => {
      if (!sel) return
      await del(`${base}/${sel.id}/attachments/${a.id}`)
      await reload()
    }, `${a.friendlyName} could not be removed.`)

  /* The toolbar writes plain Markdown into the text box: it wraps the selection or marks the line. */
  const edit = (kind: 'heading' | 'bold' | 'list' | 'link') => {
    const ta = bodyRef.current
    if (!ta || !form) return
    const { selectionStart: a, selectionEnd: b, value } = ta
    const chosen = value.slice(a, b)
    let next = value
    let caret = b
    if (kind === 'bold') {
      next = `${value.slice(0, a)}**${chosen || 'bold'}**${value.slice(b)}`
      caret = a + 2 + (chosen || 'bold').length + 2
    } else if (kind === 'link') {
      next = `${value.slice(0, a)}[${chosen || 'link text'}](https://)${value.slice(b)}`
      caret = a + (chosen || 'link text').length + 3 + 8
    } else {
      const prefix = kind === 'heading' ? '## ' : '- '
      const lineStart = value.lastIndexOf('\n', a - 1) + 1
      next = `${value.slice(0, lineStart)}${prefix}${value.slice(lineStart)}`
      caret = b + prefix.length
    }
    setForm({ ...form, body: next })
    requestAnimationFrame(() => {
      ta.focus()
      ta.setSelectionRange(caret, caret)
    })
  }

  const disabled = busy || lockedByOther
  const audienceLabel = (a: BriefingAudience) =>
    a === 'everyone' ? `Everyone on ${side}` : a === 'leaders' ? 'Leaders only' : 'Co-leaders only (never sent)'

  return frame(
    <>
      <div className="flex items-start justify-between gap-4">
        <h1 className="text-[28px] font-bold leading-tight text-fg">Briefing</h1>
        {/* B02 (#1024, #1246): staff reach the reader here, because the sidebar link opens this editor. */}
        <Link to={`/plans/${planId}/briefing/read`} className="inline-flex items-center gap-2 rounded-control border border-line px-3.5 py-2 text-[14px] font-semibold text-fg no-underline">
          <Eye size={16} aria-hidden /> Read as a player
        </Link>
      </div>
      <p className="mt-1 max-w-[900px] text-[14.5px] text-muted">
        {side} reads this on the web before the event. Sections marked “In Tracking” are also in {side}&rsquo;s Event briefing in BLUFOR Tracking.
      </p>

      {message && <Note tone={message.tone === 'error' ? 'error' : 'info'} className="mt-4"><span role="status">{message.text}</span></Note>}

      {sections.length === 0 ? (
        <Card className="mt-6 p-8 text-center" data-testid="briefing-empty">
          <h2 className="text-lg font-bold text-fg">No briefing sections yet</h2>
          <p className="mx-auto mt-2 max-w-[460px] text-[14.5px] text-muted">
            Start with the outline: Situation, Mission, Schedule, What to bring, Rules.
          </p>
          <div className="mt-5 flex flex-wrap justify-center gap-3">
            <Button onClick={addOutline} disabled={busy}>Add the outline</Button>
            <Button variant="ghost" onClick={addSection} disabled={busy}>Add one section</Button>
          </div>
        </Card>
      ) : (
        <div className="mt-6 grid grid-cols-1 gap-4 lg:grid-cols-[300px_minmax(0,1fr)_320px]">
          {/* grid-cols-1 is minmax(0, 1fr). Without it the phone's one column grows to the widest card's
              min-content, and the page scrolls sideways (#1375: 395 px at 390, 343 px at 320). */}
          {/* ── the list of sections ── */}
          <Card className="p-3" aria-label="Sections">
            <div className="flex items-center justify-between px-1 pb-2 pt-1">
              <h2 className="text-[15px] font-bold text-fg">Sections</h2>
              <button type="button" onClick={addSection} disabled={busy} className="flex items-center gap-1 text-sm font-semibold text-link disabled:opacity-50">
                <Plus size={14} aria-hidden /> Add
              </button>
            </div>
            <ul className="space-y-1">
              {sections.map((s, i) => {
                const on = s.id === selectedId
                const other = !!s.lock && !s.lock.mine
                return (
                  <li key={s.id} className={cn('flex items-center gap-1 rounded-control border p-1', on ? 'border-link bg-panel' : 'border-transparent')}>
                    <button type="button" onClick={() => switchTo(s.id)} aria-current={on ? 'true' : undefined} className="min-w-0 flex-1 rounded-chip px-2 py-1.5 text-left">
                      <span className="block truncate text-sm font-semibold text-fg">{s.title}</span>
                      <span className={cn('block text-xs', s.audience === 'leaders' ? 'text-warn' : 'text-muted')}>{audienceLabel(s.audience)}</span>
                    </button>
                    <span className="flex shrink-0 items-center gap-1">
                      {on && dirty && <Chip tone="amber">Unsaved</Chip>}
                      {!(on && dirty) && !s.publishedAt && <Chip tone="amber">Draft</Chip>}
                      {!(on && dirty) && !!s.publishedAt && s.hasUnpublishedChanges && <Chip tone="amber">Edited</Chip>}
                      {other && <Lock size={16} className="text-muted" aria-label={`Open in ${s.lock!.name}'s browser`} />}
                    </span>
                    <span className="flex shrink-0 flex-col">
                      <button type="button" aria-label={`Move ${s.title} up`} disabled={busy || i === 0} onClick={() => move(s.id, -1)} className="p-0.5 text-muted disabled:opacity-30"><ArrowUp size={14} aria-hidden /></button>
                      <button type="button" aria-label={`Move ${s.title} down`} disabled={busy || i === sections.length - 1} onClick={() => move(s.id, 1)} className="p-0.5 text-muted disabled:opacity-30"><ArrowDown size={14} aria-hidden /></button>
                    </span>
                  </li>
                )
              })}
            </ul>
            {sections.some((s) => !!s.lock && !s.lock.mine) && (
              <p className="mt-3 px-1 text-[12.5px] leading-snug text-muted">
                A section with a lock is open in someone else&rsquo;s browser. You can read it; editing unlocks when they leave or after 10 minutes idle.
              </p>
            )}
          </Card>

          {/* ── the editor ── */}
          {sel && form && (
            <Card className="p-5" data-testid="briefing-editor">
              {lockedByOther && (
                <Note tone="warn" className="mb-4">
                  <span role="status">
                    {holder} has this section open, so you can read it but not change it.{' '}
                    <button type="button" className="font-semibold underline" onClick={() => { setRefused(false); setRetry((n) => n + 1) }}>Try again</button>
                  </span>
                </Note>
              )}
              <Field label="Section title" htmlFor="section-title">
                <Input id="section-title" value={form.title} maxLength={200} disabled={disabled}
                  onChange={(e) => setForm({ ...form, title: e.target.value })} />
              </Field>

              <div className="mt-4 flex flex-wrap items-center gap-1 rounded-control border border-line bg-ink px-2 py-1.5" role="toolbar" aria-label="Formatting">
                {([['heading', Heading, 'Heading'], ['bold', Bold, 'Bold'], ['list', List, 'Bulleted list'], ['link', Link2, 'Link']] as const).map(([k, Icon, label]) => (
                  <button key={k} type="button" aria-label={label} title={label} disabled={disabled || mode === 'preview'} onClick={() => edit(k)} className="rounded-tag p-1.5 text-muted hover:text-fg disabled:opacity-40">
                    <Icon size={18} aria-hidden />
                  </button>
                ))}
                <button type="button" aria-label="Attach a file" title="Attach a file" disabled={disabled} onClick={() => fileRef.current?.click()} className="rounded-tag p-1.5 text-muted hover:text-fg disabled:opacity-40">
                  <FileIcon size={18} aria-hidden />
                </button>
                <span className="ml-auto flex gap-3 text-[13px] font-semibold" role="group" aria-label="View">
                  <button type="button" aria-pressed={mode === 'write'} onClick={() => setMode('write')} className={mode === 'write' ? 'text-fg' : 'text-muted'}>Write</button>
                  <button type="button" aria-pressed={mode === 'preview'} onClick={() => setMode('preview')} className={mode === 'preview' ? 'text-fg' : 'text-muted'}>Preview</button>
                </span>
              </div>

              {mode === 'write' ? (
                <textarea
                  ref={bodyRef}
                  aria-label="Section text"
                  value={form.body}
                  disabled={disabled}
                  maxLength={100_000}
                  onChange={(e) => setForm({ ...form, body: e.target.value })}
                  className="mt-3 block min-h-[360px] w-full rounded-control border-2 border-link bg-panel p-4 text-[14.5px] leading-relaxed text-fg disabled:opacity-70"
                />
              ) : (
                <div className="mt-3 min-h-[360px] rounded-control border border-line bg-panel p-4" aria-label="Preview">
                  {form.body.trim() ? <Markdown source={form.body} /> : <p className="text-muted">Nothing to preview yet.</p>}
                </div>
              )}

              <h3 className="mt-6 text-sm font-bold text-fg">Attachments</h3>
              <ul className="mt-2 space-y-2">
                {sel.attachments.map((a) => (
                  <li key={a.id} className="flex items-center gap-3 rounded-control border border-line bg-ink px-3 py-2.5 text-[13.5px] text-fg">
                    <FileIcon size={18} className="text-muted" aria-hidden />
                    <span className="min-w-0 flex-1 truncate">{a.friendlyName} · {kb(a.fileSizeBytes)}</span>
                    <button type="button" disabled={disabled} onClick={() => onRemoveFile(a)} aria-label={`Remove ${a.friendlyName}`} className="font-semibold text-err disabled:opacity-40">Remove</button>
                  </li>
                ))}
              </ul>
              <input ref={fileRef} type="file" className="sr-only" tabIndex={-1} aria-label="Choose a file" accept="application/pdf,image/png,image/jpeg,image/gif"
                onChange={(e) => onFile(e.target.files?.[0])} />
              <p className="mt-2 text-[13px] text-muted">PDF or images, up to 25 MB each. A briefing holds up to 150 MB.</p>
            </Card>
          )}

          {/* ── who reads it, and publishing ── */}
          {sel && form && (
            <div className="space-y-4">
              <Card className="p-5">
                <fieldset disabled={disabled}>
                  <legend className="text-[15px] font-bold text-fg">Who can read this section</legend>
                  {(['everyone', 'leaders', 'coLeaders'] as const).map((a) => (
                    <label key={a} className="mt-2.5 flex items-center gap-2.5 text-sm text-fg">
                      <input type="radio" name="audience" checked={form.audience === a}
                        onChange={() => setForm({ ...form, audience: a, inTracking: a === 'coLeaders' ? false : form.inTracking })} />
                      {audienceLabel(a)}
                    </label>
                  ))}
                  <p className="mt-2 pl-6 text-xs leading-snug text-muted">Leaders = squad leader and up. Put objectives in the leaders&rsquo; annex.</p>
                </fieldset>
                <hr className="my-4 border-line" />
                <h3 className="text-[15px] font-bold text-fg">BLUFOR Tracking</h3>
                <label className={cn('mt-3 flex items-start gap-3', form.audience === 'coLeaders' && 'opacity-60')}>
                  <input type="checkbox" role="switch" className="mt-1" checked={form.inTracking}
                    disabled={disabled || form.audience === 'coLeaders'}
                    onChange={(e) => setForm({ ...form, inTracking: e.target.checked })} />
                  <span>
                    <span className="block text-sm font-semibold text-fg">In the Event briefing</span>
                    <span className="block text-[13px] leading-snug text-muted">{side} reads it offline in Tracking, with the files. Not an order.</span>
                  </span>
                </label>
                {form.audience === 'coLeaders' && (
                  <p className="mt-3 text-xs leading-snug text-muted">Off and locked for co-leaders-only sections: the Event briefing has only everyone or leaders.</p>
                )}
                <hr className="my-4 border-line" />
                <p className="text-[13px] text-muted">
                  {sel.publishedAt ? `Last published ${when(sel.publishedAt)}${sel.publishedBy ? ` by ${sel.publishedBy}` : ''}` : 'Not published yet'}
                </p>
              </Card>

              <Card className="p-5">
                {dirty ? <Chip tone="amber">Unsaved changes</Chip>
                  : !sel.publishedAt ? <Chip tone="amber">Draft</Chip>
                  : sel.hasUnpublishedChanges ? <Chip tone="amber">Saved, not published</Chip>
                  : <Chip tone="green">Published</Chip>}
                <p className="mt-3 text-[13.5px] leading-snug text-muted">Players see the last published version until you publish.</p>
                <Button block className="mt-4" onClick={onPublish} disabled={disabled}>Publish changes</Button>
                <Button block variant="ghost" className="mt-3" onClick={onSaveDraft} disabled={disabled || !dirty}>Save draft</Button>
                {armed ? (
                  <div className="mt-3 flex gap-2">
                    <Button variant="danger" className="flex-1" onClick={onRemoveSection} disabled={disabled}>Delete it</Button>
                    <Button variant="ghost" className="flex-1" onClick={() => setArmed(false)}>Keep it</Button>
                  </div>
                ) : (
                  <Button block variant="ghost" className="mt-3" onClick={() => setArmed(true)} disabled={disabled}>Delete this section</Button>
                )}
              </Card>
            </div>
          )}
        </div>
      )}
      <LeaveDialog blocker={blocker} what="Briefing section" />
    </>,
  )
}
