import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { Check, Filter, FileText, Upload, Users, AlertTriangle, Type, Bot } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { ColumnsMatched, ColumnMatchTable } from '@/components/ColumnMatch'
import { AlreadyOnListChoice } from '@/components/AlreadyOnList'
import { ApiError, get, post, type RecruitingView } from '@/lib/api'
import {
  alreadyListedRows, commitImport, previewFile, previewText,
  type ImportPreview, type Overrides, type PlayerRow, type RosterField,
} from '@/lib/importApi'
import { cn } from '@/lib/utils'

/** Just what this screen reads from the plan. */
interface PlanFacts {
  id: string
  eventName: string
  sideName: string
  shortName: string | null
}

type SourceId = 'ticket' | 'paste' | 'form' | 'discord'

interface SourceOption {
  id: SourceId
  title: string
  hint: string
  kind: 'file' | 'text'
  Icon: typeof Upload
  /** A short example of what this option wants, shown before anything is chosen. */
  example: string
  exampleLead: string
  accept?: string
}

/**
 * The four ways in, in the order the board puts them. The ticket export is FIRST and chosen by
 * default: it is the one source that carries an address for most people, and every other option
 * leaves the leader chasing emails afterwards.
 */
const SOURCES: SourceOption[] = [
  {
    id: 'ticket',
    title: 'Ticket export',
    hint: 'Excel and CSV · best',
    kind: 'file',
    Icon: Upload,
    accept: '.csv,.tsv,.txt,.xlsx,.xls',
    exampleLead: 'The file your ticket seller gives you. Its first row names the columns:',
    example: 'Order #, Buyer Name, Buyer Email, Attendee Name, Attendee Email, Callsign, Team, Ticket Type',
  },
  {
    id: 'paste',
    title: 'Paste names',
    hint: 'Facebook, group chat',
    kind: 'text',
    Icon: Type,
    exampleLead: 'Select the list and paste it. The lines between the names do not matter:',
    example: 'Dana Ruiz\nGoing · 2 mutual friends\nMessage\nSam Patel\nGoing',
  },
  {
    id: 'form',
    title: 'Google Form',
    hint: 'Sheet or CSV',
    kind: 'file',
    Icon: FileText,
    accept: '.csv,.tsv,.txt,.xlsx,.xls',
    exampleLead: 'Download the answers as a sheet. Its first row names the questions:',
    example: 'Timestamp, Email Address, Full name, What is your callsign?, Which side?, Discord name',
  },
  {
    id: 'discord',
    title: 'Discord',
    hint: 'Bot or channel list',
    kind: 'text',
    Icon: Bot,
    exampleLead: 'Paste the member list. One name a line, with the status lines left in:',
    example: 'dana.ruiz\nOnline\nsam_patel\nIdle\nrae.lin',
  },
]

const PASTE_LABEL: Record<SourceId, string> = {
  ticket: 'Pasted rows',
  paste: 'Copied from your Facebook event’s "Going" list',
  form: 'Pasted form answers',
  discord: 'Copied from your Discord member list',
}

/**
 * "Bring your people", step 3 of Plan my side (boards C03 and C03c).
 *
 * <p>NOTHING HERE IS STORED until the leader presses the last button. Every count on the screen
 * comes from a preview, and a preview has no write path at all: somebody pastes a list of other
 * people's names and addresses to see what would happen, and what they are still deciding about
 * must not reach the database.</p>
 */
export function PlanStepPeoplePage() {
  const { planId = '' } = useParams()
  const navigate = useNavigate()

  const [source, setSource] = useState<SourceId>('ticket')
  const [file, setFile] = useState<File | null>(null)
  const [text, setText] = useState('')
  const [emails, setEmails] = useState('')
  const [alsoEmails, setAlsoEmails] = useState(false)
  const [allSides, setAllSides] = useState(false)
  const [overrides, setOverrides] = useState<Overrides>({})
  const [matching, setMatching] = useState(false)
  /* UNTICKED, and it stays unticked on every re-render. An import that mails a ticket list because
   * a default was true cannot be taken back. */
  const [emailNow, setEmailNow] = useState(false)
  /* C03d (#1147): "Skip these" is the default. Every new preview starts there again, so a leader
     who edits the paste is asked about the names in front of them, not the last ones. */
  const [addAnyway, setAddAnyway] = useState(false)

  const [preview, setPreview] = useState<ImportPreview | null>(null)
  const [reading, setReading] = useState(false)
  const [failed, setFailed] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  const fileInput = useRef<HTMLInputElement>(null)

  const { data: plan } = useQuery({
    queryKey: ['plan', planId],
    queryFn: () => get<PlanFacts>(`/plans/${planId}`),
    enabled: !!planId && planId !== 'new',
  })

  const short = plan?.shortName ?? plan?.sideName ?? 'your side'
  const option = SOURCES.find((s) => s.id === source) ?? SOURCES[0]
  const pasted = useMemo(
    () => (alsoEmails && emails.trim() ? `${text}\n${emails}` : text),
    [text, emails, alsoEmails],
  )

  /* Re-read whenever anything the preview depends on changes. A preview is a pure read, so this
   * can run on every keystroke; the delay is here so a long paste is parsed once, not per letter. */
  useEffect(() => {
    if (!planId || planId === 'new') return
    const wantsFile = option.kind === 'file'
    if (wantsFile && !file) { setPreview(null); return }
    if (!wantsFile && !pasted.trim()) { setPreview(null); return }

    let dropped = false
    const timer = setTimeout(() => {
      setReading(true)
      setFailed(null)
      const run = wantsFile && file
        ? previewFile(planId, file, overrides, allSides)
        : previewText(planId, pasted, overrides, allSides)
      run
        .then((p) => { if (!dropped) { setPreview(p); setAddAnyway(false) } })
        .catch((e: unknown) => {
          if (dropped) return
          setPreview(null)
          setFailed(e instanceof ApiError ? e.message : 'That could not be read. Try another file.')
        })
        .finally(() => { if (!dropped) setReading(false) })
    }, wantsFile ? 0 : 350)

    return () => { dropped = true; clearTimeout(timer) }
  }, [planId, option.kind, file, pasted, overrides, allSides])

  if (!planId || planId === 'new') {
    return (
      <main className="mx-auto w-full max-w-[880px] px-4 pb-16 pt-10 md:px-6">
        <Note tone="info">
          Start with the event first.{' '}
          <button type="button" className="font-semibold text-link" onClick={() => navigate('/plans/new')}>
            Go to step 1
          </button>
        </Note>
      </main>
    )
  }

  function pick(id: SourceId) {
    setSource(id)
    setPreview(null)
    setOverrides({})
    setMatching(false)
    setFailed(null)
  }

  function override(index: number, field: RosterField) {
    setOverrides((o) => ({ ...o, [index]: field }))
  }

  async function finish(withImport: boolean) {
    setSaving(true)
    setFailed(null)
    try {
      if (withImport && preview && !preview.isFatal) await commitImport(planId, preview, emailNow, addAnyway)
      /* C04 PROMISES A LIVE LINK, so there has to be one. The link used to be made only when a
         leader pressed "Open the link" on the Recruiting page, so a new account reached C04 with
         no link card at all.
      
         ONLY WHEN THERE IS NONE. Opening the link also clears a manual close, so doing it
         blindly would reopen a link a leader had shut on purpose if they came back to this step. */
      const current = await get<RecruitingView>(`/plans/${planId}/recruiting`)
      if (!current.slug) await post(`/plans/${planId}/recruiting/link`)

      /* C04, "Raven is ready", not the Recruiting page. The leader has just made the side, so the
         first thing they should see is that it worked and what to do next. */
      navigate(`/plans/${planId}/ready`)
    } catch (e: unknown) {
      setFailed(e instanceof ApiError ? e.message : 'That did not save. Try again.')
    } finally {
      setSaving(false)
    }
  }

  const summary = preview?.summary
  /* THE SIDE FILTER IS A FILE'S PROBLEM. A ticket export holds both sides and has to be cut down
   * to ours. A pasted list of names does not: the reader synthesises a team column for it, and one
   * line naming a club is enough to make a filter look possible and drop every name. */
  const canFilter = !!preview && option.kind === 'file'
    && preview.columns.some((c) => c.field === 'Side' || c.field === 'Team')
  const emptyAfterFilter = canFilter && !!summary && summary.sourceRowCount > 0 && summary.afterSideFilter === 0
  /* The places this import really makes: the server skips the matches unless the leader says
     "Add them anyway", so the count on the screen follows the choice. */
  const skippedRows = preview && !addAnyway ? alreadyListedRows(preview) : 0
  const places = summary ? summary.placesToClaim - skippedRows : 0
  const alreadyOnList = preview && !preview.isFatal ? (
    <AlreadyOnListChoice
      names={preview.alreadyOnList ?? []}
      side={short}
      newCount={summary ? summary.placesToClaim - alreadyListedRows(preview) : 0}
      totalCount={summary?.placesToClaim ?? 0}
      addAnyway={addAnyway}
      onChange={setAddAnyway}
    />
  ) : null

  return (
    <main data-testid="plan-step-people" className="mx-auto w-full max-w-[1000px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <p className="m-0 text-[13px] text-muted">
        Plan my side · {plan?.eventName ?? ''} <span className="text-muted">(draft saved)</span>
      </p>
      <h1 className="mt-1 text-[28px] font-bold leading-tight tracking-tight">Bring your people</h1>

      <Stepper />

      <div className="mt-7 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" role="radiogroup" aria-label="Where your people come from">
        {SOURCES.map((s) => (
          <button
            key={s.id}
            type="button"
            role="radio"
            aria-checked={source === s.id}
            data-testid={`source-${s.id}`}
            onClick={() => { pick(s.id) }}
            className={cn(
              'flex items-start gap-3 rounded-card border p-4 text-left transition-colors',
              source === s.id ? 'border-link bg-info-bg' : 'border-line bg-panel hover:bg-raised',
            )}
          >
            <span className={cn('mt-0.5 grid h-[18px] w-[18px] shrink-0 place-items-center rounded-full border',
              source === s.id ? 'border-link bg-link' : 'border-control')}>
              {source === s.id && <span className="h-[6px] w-[6px] rounded-full bg-white" />}
            </span>
            <s.Icon size={16} aria-hidden className="mt-0.5 shrink-0 text-muted" />
            <span className="min-w-0">
              <span className="block text-[15px] font-semibold">{s.title}</span>
              <span className="block text-[12.5px] text-muted">{s.hint}</span>
            </span>
          </button>
        ))}
      </div>

      {option.kind === 'file' ? (
        <FilePicker
          option={option}
          file={file}
          preview={preview}
          inputRef={fileInput}
          onPick={(f) => { setFile(f); setOverrides({}); setMatching(false) }}
        />
      ) : (
        <PasteBox
          option={option}
          text={text}
          emails={emails}
          alsoEmails={alsoEmails}
          onText={setText}
          onEmails={setEmails}
          onAlsoEmails={setAlsoEmails}
          preview={preview}
        />
      )}

      {reading && <p className="mt-4 text-[13.5px] text-muted" aria-busy="true">Reading your list…</p>}
      {failed && <Note tone="error" className="mt-4">{failed}</Note>}
      {preview?.isFatal && <Note tone="error" className="mt-4">{preview.fatalMessage}</Note>}

      {preview && !preview.isFatal && summary && (
        <>
          {option.kind === 'file' && (
            <Card className="mt-4 p-5">
              <div className="flex items-center justify-between gap-3">
                <h2 className="m-0 text-[15px] font-semibold">Columns matched</h2>
                <button type="button" className="text-[13.5px] font-semibold text-link"
                        onClick={() => { setMatching((m) => !m) }}>
                  {matching ? 'Done' : 'Change'}
                </button>
              </div>
              <div className="mt-4">
                {matching ? (
                  <div className="relative overflow-x-auto">
                    <ColumnMatchTable columns={preview.columns} overrides={overrides} onChange={override} />
                  </div>
                ) : (
                  <ColumnsMatched columns={preview.columns} />
                )}
              </div>
            </Card>
          )}

          {canFilter && (
            <div
              data-testid="side-filter"
              className={cn('mt-4 flex flex-wrap items-center justify-between gap-3 rounded-card border px-4 py-3',
                emptyAfterFilter ? 'border-warn-line bg-warn-bg' : 'border-link bg-info-bg')}
            >
              <span className="flex items-center gap-2.5 text-[14px]">
                <Filter size={16} aria-hidden className="text-link" />
                {allSides
                  ? `Importing every row · ${summary.sourceRowCount} rows`
                  : `Import only rows where Team = ${short} · ${summary.afterSideFilter} of ${summary.sourceRowCount} rows`}
              </span>
              <button type="button" className="text-[13.5px] font-semibold text-link"
                      onClick={() => { setAllSides((a) => !a) }}>
                Change
              </button>
            </div>
          )}

          {emptyAfterFilter && !allSides && (
            <Note tone="warn" className="mt-3">
              No row in this file says {short}. Press Change above to import every row, or pick the
              column that names the side.
            </Note>
          )}

          {alreadyOnList}

          {option.kind === 'file' ? (
            <>
              <BuyerExample preview={preview} />
              <Card className="mt-4 p-5" data-testid="people-counts">
                <h2 className="m-0 text-[16px] font-bold">
                  {summary.afterSideFilter} {allSides ? 'rows' : `${short} rows`} &rarr; {preview.players.length} players
                </h2>
                <p className="mt-2 m-0 text-[13.5px] leading-relaxed">
                  {summary.withEmail} with their own email · {places} with no attendee
                  email become places to claim (we never use the buyer&apos;s email for them)
                  {summary.callsignsToFix > 0 && ` · ${summary.callsignsToFix} callsigns to pick later`}.
                </p>
                <p className="mt-2 m-0 text-[12.5px] text-muted">
                  Got this file from the event organizer, or from your own ticket sales. Planning
                  never sells tickets.
                </p>
              </Card>
            </>
          ) : (
            <PasteSummary preview={preview} short={short} lines={countLines(pasted)} places={places} />
          )}

          {summary.newWithEmail > 0 && (
            <label className="mt-5 flex cursor-pointer items-start gap-2.5" data-testid="email-now">
              <input
                type="checkbox"
                checked={emailNow}
                onChange={(e) => { setEmailNow(e.target.checked) }}
                className="mt-0.5 h-[18px] w-[18px] shrink-0 accent-button"
              />
              <span>
                <span className="block text-[14px]">
                  Email the {summary.newWithEmail} players the {short} link now
                </span>
                <span className="mt-0.5 block text-[12.5px] text-muted">
                  Off by default. Or{' '}
                  <button type="button" className="font-semibold text-link"
                          onClick={() => void finish(false)}>
                    skip the file and just share the link
                  </button>.
                </span>
              </span>
            </label>
          )}
        </>
      )}

      <div className="mt-10 flex items-center justify-between gap-3 border-t border-line pt-5">
        <Button variant="ghost" onClick={() => navigate('/plans/new/side')}>Back</Button>
        <Button onClick={() => void finish(true)} disabled={saving}>Create {short}</Button>
      </div>
    </main>
  )
}

function FilePicker({
  option, file, preview, inputRef, onPick,
}: {
  option: SourceOption
  file: File | null
  preview: ImportPreview | null
  inputRef: React.RefObject<HTMLInputElement | null>
  onPick: (f: File) => void
}) {
  return (
    <>
      <input
        ref={inputRef}
        type="file"
        accept={option.accept}
        className="sr-only"
        aria-label={`${option.title} file`}
        onChange={(e) => { const f = e.target.files?.[0]; if (f) onPick(f) }}
      />
      {file ? (
        <Card className="mt-4 flex flex-wrap items-center justify-between gap-3 p-4" data-testid="chosen-file">
          <span className="flex min-w-0 items-start gap-3">
            <FileText size={18} aria-hidden className="mt-0.5 shrink-0 text-muted" />
            <span className="min-w-0">
              <span className="block truncate text-[15px] font-semibold">{file.name}</span>
              <span className="block text-[12.5px] text-muted">
                {preview
                  ? `${preview.summary.sourceRowCount} rows · ${preview.columns.length} columns · read just now`
                  : 'Reading…'}
              </span>
            </span>
          </span>
          <button type="button" className="text-[13.5px] font-semibold text-link"
                  onClick={() => inputRef.current?.click()}>
            Choose another file
          </button>
        </Card>
      ) : (
        <Card className="mt-4 p-5">
          <p className="m-0 text-[13.5px] text-muted">{option.exampleLead}</p>
          <pre className="mt-2 relative overflow-x-auto rounded-control bg-ink px-3 py-2 font-mono text-[12.5px] text-muted">{option.example}</pre>
          <Button className="mt-4" onClick={() => inputRef.current?.click()}>Choose a file</Button>
        </Card>
      )}
    </>
  )
}

function PasteBox({
  option, text, emails, alsoEmails, onText, onEmails, onAlsoEmails, preview,
}: {
  option: SourceOption
  text: string
  emails: string
  alsoEmails: boolean
  onText: (v: string) => void
  onEmails: (v: string) => void
  onAlsoEmails: (v: boolean) => void
  preview: ImportPreview | null
}) {
  const kept = preview?.players.slice(0, 6) ?? []
  const dropped = useMemo(() => droppedLines(text, preview), [text, preview])

  return (
    <>
      <label htmlFor="paste" className="mt-5 block text-[13px] font-medium text-fg/90">
        {PASTE_LABEL[option.id]}
      </label>
      <div className="mt-2 grid gap-4 lg:grid-cols-2">
        <textarea
          id="paste"
          value={text}
          onChange={(e) => { onText(e.target.value) }}
          placeholder={option.example}
          rows={10}
          className="w-full rounded-note border border-control bg-ink px-3 py-2.5 font-mono text-[13px] text-fg outline-none focus:border-link"
        />
        {kept.length > 0 ? (
          <Card className="p-5" data-testid="kept-names">
            <h2 className="m-0 text-[15px] font-semibold">We keep the names</h2>
            <ul className="mt-3 m-0 flex list-none flex-col gap-2 p-0">
              {kept.map((p, i) => (
                <li key={`${p.name ?? ''}-${String(i)}`} className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
                  <Check size={15} aria-hidden className="text-ok" />
                  <span className="text-[14px] font-medium">{p.name}</span>
                  {p.team && <span className="text-[12.5px] text-muted">team: {p.team}</span>}
                  {p.email && <span className="text-[12.5px] text-muted">{p.email}</span>}
                </li>
              ))}
            </ul>
            {dropped && <p className="mt-3 m-0 text-[12.5px] text-muted">Removed: {dropped}</p>}
          </Card>
        ) : (
          <Card className="p-5">
            <p className="m-0 text-[13.5px] text-muted">{option.exampleLead}</p>
            <pre className="mt-2 relative overflow-x-auto rounded-control bg-ink px-3 py-2 font-mono text-[12.5px] text-muted">{option.example}</pre>
          </Card>
        )}
      </div>

      <label className="mt-4 flex cursor-pointer items-start gap-2.5">
        <input type="checkbox" checked={alsoEmails} onChange={(e) => { onAlsoEmails(e.target.checked) }}
               className="mt-0.5 h-[18px] w-[18px] shrink-0 accent-button" />
        <span className="text-[14px]">Also paste emails, if you have them (from a Google Form or a sign-up sheet)</span>
      </label>
      {alsoEmails && (
        <textarea
          value={emails}
          aria-label="Names and emails"
          onChange={(e) => { onEmails(e.target.value) }}
          placeholder={'Dana Ruiz, dana.ruiz@example.com\nSam Patel, sam.patel@example.com'}
          rows={4}
          className="mt-2 w-full rounded-note border border-control bg-ink px-3 py-2.5 font-mono text-[13px] text-fg outline-none focus:border-link"
        />
      )}
      <p className="mt-2 m-0 text-[12.5px] text-muted">
        Have a sheet too? Add it next: CSV and Google Form rows join these names by name or email.
      </p>
    </>
  )
}

/** What the reader threw away, named back to the leader so a lost name is noticed. */
function droppedLines(text: string, preview: ImportPreview | null): string | null {
  if (!preview) return null
  const kept = new Set(preview.players.map((p) => (p.name ?? '').trim().toLowerCase()))
  const seen = new Set<string>()
  const junk: string[] = []
  for (const raw of text.split('\n')) {
    const line = raw.trim()
    if (!line || kept.has(line.toLowerCase()) || seen.has(line.toLowerCase())) continue
    seen.add(line.toLowerCase())
    junk.push(line)
    if (junk.length === 4) break
  }
  const repeats = preview.issues.some((i) => i.kind === 'MergedRepeat')
  if (junk.length === 0) return repeats ? 'repeats.' : null
  return `${junk.map((j) => `"${j}"`).join(', ')}${repeats ? ', repeats.' : '.'}`
}

/** Lines the leader actually pasted. A blank line is not a line they typed anything on. */
function countLines(text: string): number {
  return text.split('\n').filter((l) => l.trim()).length
}

/**
 * C03c's counts: lines in, names out, and what the leader does with them.
 *
 * <p>The LINES are counted here, from what the leader pasted, not taken from the preview. The
 * reader's row count is what survived it, so using that number printed "4 lines → 4 names" over a
 * paste of eleven lines and hid the whole point of the screen: most of a Going list is not names.</p>
 */
function PasteSummary({ preview, short, lines, places }: {
  preview: ImportPreview; short: string; lines: number
  /** Places this import makes, after the C03d choice. */
  places: number
}) {
  const repeats = preview.issues.filter((i) => i.kind === 'MergedRepeat')
  return (
    <Card className="mt-4 flex flex-col gap-3 p-5" data-testid="people-counts">
      <h2 className="m-0 text-[16px] font-bold">
        {lines} lines &rarr; {preview.players.length} names
      </h2>
      <p className="m-0 flex items-start gap-2.5 text-[13.5px]">
        <Check size={16} aria-hidden className="mt-0.5 shrink-0 text-ok" />
        {(preview.alreadyOnList ?? []).length > 0
          ? `${places} new ${places === 1 ? 'place' : 'places'} on ${short}, one per name. No emails needed from you.`
          : `${places} places on ${short}, one per name. No emails needed from you.`}
      </p>
      <p className="m-0 flex items-start gap-2.5 text-[13.5px]">
        <Users size={16} aria-hidden className="mt-0.5 shrink-0 text-link" />
        Share the {short} link in your Facebook group or group text: each player claims their name,
        adds their own email and callsign.
      </p>
      {repeats.length > 0 && (
        <p className="m-0 flex items-start gap-2.5 text-[13.5px]">
          <AlertTriangle size={16} aria-hidden className="mt-0.5 shrink-0 text-warn" />
          {repeats.length} {repeats.length === 1 ? 'name appears' : 'names appear'} twice: kept once,
          check them on the next page.
        </p>
      )}
    </Card>
  )
}

/** The first order whose buyer holds more than one attendee ticket, or null when there is none. */
function sharedOrder(players: PlayerRow[]): { buyer: string; list: PlayerRow[] } | null {
  const byBuyer = new Map<string, PlayerRow[]>()
  for (const p of players) {
    if (!p.buyerEmail) continue
    const list = byBuyer.get(p.buyerEmail) ?? []
    list.push(p)
    byBuyer.set(p.buyerEmail, list)
  }
  for (const [buyer, list] of byBuyer) if (list.length > 1) return { buyer, list }
  return null
}

/**
 * One order with several attendee tickets, drawn out in full.
 *
 * <p>This is the case that goes wrong silently. The buyer's address is on every row, so matching on
 * it would collapse three players into the one person who paid; a leader who sees three names here
 * knows it did not happen, and a leader who sees "no attendee email · place to claim" knows why
 * that person has no link yet.</p>
 */
function BuyerExample({ preview }: { preview: ImportPreview }) {
  const group = sharedOrder(preview.players)

  if (!group) return null
  const first = group.list[0]
  return (
    <Card className="mt-4 p-5" data-testid="buyer-example">
      <h2 className="m-0 text-[15px] font-bold">
        One buyer, {group.list.length} tickets &rarr; {group.list.length} players
      </h2>
      <p className="mt-1 m-0 font-mono text-[12.5px] text-muted">
        {first.ticketNumber ? `Order ${first.ticketNumber} · ` : ''}
        paid by {group.buyer}
        {first.ticketType ? ` · ${group.list.length} × ${first.ticketType}` : ''}
        {first.team ? ` · Team ${first.team}` : ''}
      </p>
      <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        {group.list.map((p, i) => (
          <div key={`${p.name ?? ''}-${String(i)}`} className="rounded-note border border-line bg-ink p-3">
            <p className="m-0 text-[14px] font-semibold">{p.name}</p>
            <p className={cn('mt-0.5 m-0 text-[12.5px]', p.isPlaceToClaim ? 'text-warn' : 'text-muted')}>
              {p.isPlaceToClaim ? 'no attendee email · place to claim' : `${p.email ?? ''} · player`}
            </p>
          </div>
        ))}
      </div>
    </Card>
  )
}

function Stepper() {
  return (
    <ol className="mt-6 flex items-center gap-3" data-testid="stepper">
      <li className="flex min-w-0 flex-1 items-center gap-3">
        <span className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-ok text-bg">
          <Check size={16} aria-hidden />
          <span className="sr-only">Event, done</span>
        </span>
        <span className="truncate text-[14px] text-muted">Event</span>
        <span className="hidden h-px flex-1 bg-ok sm:block" aria-hidden />
      </li>
      <li className="flex min-w-0 flex-1 items-center gap-3">
        <span className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-ok text-bg">
          <Check size={16} aria-hidden />
          <span className="sr-only">Your side, done</span>
        </span>
        <span className="truncate text-[14px] text-muted">Your side</span>
        <span className="hidden h-px flex-1 bg-ok sm:block" aria-hidden />
      </li>
      <li className="flex min-w-0 items-center gap-3">
        <span aria-current="step"
              className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-button text-white text-[13px] font-bold">
          3
        </span>
        <span className="truncate text-[14px] font-semibold">Your people</span>
      </li>
    </ol>
  )
}
