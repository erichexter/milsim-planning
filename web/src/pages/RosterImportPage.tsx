import { useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { Check, FileText } from 'lucide-react'
import { ClaimLinks } from '@/components/ClaimLinks'
import { Button, Card, Note } from '@/components/ui'
import { ColumnMatchTable } from '@/components/ColumnMatch'
import { AlreadyOnListChoice } from '@/components/AlreadyOnList'
import { ApiError, get } from '@/lib/api'
import {
  alreadyListedRows, commitImport, previewFile,
  type ImportPreview, type ImportResult, type Overrides, type PlayerRow, type RosterField, type RowIssue,
} from '@/lib/importApi'
import { cn } from '@/lib/utils'

interface PlanFacts {
  id: string
  eventName: string
  sideName: string
  shortName: string | null
}

type Step = 'upload' | 'match' | 'check' | 'done'

const STEPS: { id: Step; label: string }[] = [
  { id: 'upload', label: 'Upload' },
  { id: 'match', label: 'Match columns' },
  { id: 'check', label: 'Check' },
  { id: 'done', label: 'Import' },
]

type TabId = 'callsigns' | 'errors' | 'updates' | 'new'

/**
 * "Import players from a CSV" (boards R03 and R04).
 *
 * <p>Four steps, and the first three write nothing. The leader uploads, corrects the column match,
 * reads what would happen row by row, and only then presses the button that says exactly what it
 * will do ("Add 6, update 31").</p>
 *
 * <p>THE SIDE FILTER IS OFF HERE, and that is the difference from the wizard's third step. A ticket
 * export holds both sides and has to be cut down to ours. A file the leader picked for this side
 * does not: its "team" column names a club, not a side, so filtering on it matches nothing and
 * imports an empty roster without a word.</p>
 */
export function RosterImportPage() {
  const { planId = '' } = useParams()
  const navigate = useNavigate()

  const [step, setStep] = useState<Step>('upload')
  const [file, setFile] = useState<File | null>(null)
  const [overrides, setOverrides] = useState<Overrides>({})
  const [preview, setPreview] = useState<ImportPreview | null>(null)
  const [result, setResult] = useState<ImportResult | null>(null)
  const [tab, setTab] = useState<TabId>('callsigns')
  /* UNTICKED. R04 draws it unticked and says so underneath; nobody is emailed by an import that
   * was not asked to email anybody. */
  const [emailNow, setEmailNow] = useState(false)
  /* C03d (#1147): "Skip these" is the default, and a new preview starts there again. */
  const [addAnyway, setAddAnyway] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState<string | null>(null)

  const fileInput = useRef<HTMLInputElement>(null)

  const { data: plan } = useQuery({
    queryKey: ['plan', planId],
    queryFn: () => get<PlanFacts>(`/plans/${planId}`),
    enabled: !!planId,
  })
  const short = plan?.shortName ?? plan?.sideName ?? 'your side'

  async function read(next: File, withOverrides: Overrides) {
    setBusy(true)
    setFailed(null)
    try {
      const p = await previewFile(planId, next, withOverrides, true)
      setPreview(p)
      setAddAnyway(false)
      if (p.isFatal) setFailed(p.fatalMessage)
      else setStep('match')
    } catch (e: unknown) {
      setPreview(null)
      setFailed(e instanceof ApiError ? e.message : 'That file could not be read.')
    } finally {
      setBusy(false)
    }
  }

  function override(index: number, field: RosterField) {
    const next = { ...overrides, [index]: field }
    setOverrides(next)
    if (file) void read(file, next)
  }

  async function commit() {
    if (!preview) return
    setBusy(true)
    setFailed(null)
    try {
      setResult(await commitImport(planId, preview, emailNow, addAnyway))
      setStep('done')
    } catch (e: unknown) {
      setFailed(e instanceof ApiError ? e.message : 'That did not import. Try again.')
    } finally {
      setBusy(false)
    }
  }

  const summary = preview?.summary
  /* The server skips names already on the list unless the leader says "Add them anyway", so the
     count on the button follows the choice. */
  const listedRows = preview ? alreadyListedRows(preview) : 0
  const adding = summary ? summary.newPlayers - (addAnyway ? 0 : listedRows) : 0

  return (
    <main data-testid="roster-import" className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <button type="button" className="m-0 text-[13px] text-muted hover:text-fg"
              onClick={() => navigate(`/plans/${planId}/roster`)}>
        Roster ›
      </button>
      <h1 className="mt-1 text-[26px] font-bold tracking-tight">Import players from a CSV</h1>

      <Stepper step={step} />

      {file && (
        <Card className="mt-6 flex flex-wrap items-center justify-between gap-3 p-4" data-testid="chosen-file">
          <span className="flex min-w-0 items-start gap-3">
            <FileText size={18} aria-hidden className="mt-0.5 shrink-0 text-muted" />
            <span className="min-w-0">
              <span className="block truncate text-[15px] font-semibold">{file.name}</span>
              <span className="block text-[12.5px] text-muted">
                {preview
                  ? `${preview.summary.sourceRowCount} rows · ${preview.columns.length} columns · uploaded just now`
                  : 'Reading…'}
              </span>
            </span>
          </span>
          <button type="button" className="text-[13.5px] font-semibold text-link"
                  onClick={() => fileInput.current?.click()}>
            Choose another file
          </button>
        </Card>
      )}

      <input
        ref={fileInput}
        type="file"
        accept=".csv,.tsv,.txt,.xlsx,.xls"
        className="sr-only"
        aria-label="Roster file"
        onChange={(e) => {
          const f = e.target.files?.[0]
          if (!f) return
          setFile(f)
          setOverrides({})
          void read(f, {})
        }}
      />

      {failed && <Note tone="error" className="mt-4">{failed}</Note>}

      {step === 'upload' && (
        <Card className="mt-6 p-6" data-testid="upload-step">
          <h2 className="m-0 text-[16px] font-semibold">Choose the file</h2>
          <p className="mt-2 m-0 text-[13.5px] text-muted">
            A CSV or an Excel sheet. Its first row names the columns, and you match them on the next
            step:
          </p>
          <pre className="mt-2 relative overflow-x-auto rounded-control bg-ink px-3 py-2 font-mono text-[12.5px] text-muted">
            full_name, email, callsign, team, facebook_name, ticket_no
          </pre>
          <Button className="mt-4" disabled={busy} onClick={() => fileInput.current?.click()}>
            Choose a file
          </Button>
        </Card>
      )}

      {step === 'match' && preview && summary && (
        <>
          <p className="mt-6 m-0 text-[14px]">
            Match each column in your file to a roster field. We guessed from the header names.
          </p>
          <Card className="mt-3 relative overflow-x-auto p-0">
            <ColumnMatchTable columns={preview.columns} overrides={overrides} onChange={override} />
          </Card>
          <Note tone="info" className="mt-4">
            Rows with the same email, or the same name, update that player (never added twice). Rows
            with no email become places to claim. You see every change on the next step.
          </Note>
          <Footer
            left={<Button variant="ghost" onClick={() => { setStep('upload') }}>Back</Button>}
            right={
              <>
                <Button variant="ghost" onClick={() => navigate(`/plans/${planId}/roster`)}>Cancel</Button>
                <Button disabled={busy} onClick={() => { setStep('check') }}>
                  Check {summary.sourceRowCount} rows
                </Button>
              </>
            }
          />
        </>
      )}

      {step === 'check' && preview && summary && (
        <>
          <div className="mt-6 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="check-counts">
            <Tile n={summary.newPlayers} label="new players" tone="ok" />
            <Tile n={summary.updatesAndMergedRepeats} label="updates and merged repeats" tone="link" />
            <Tile n={summary.callsignsToFix} label="callsigns to fix: imported, marked" tone="warn" />
            <Tile n={summary.errors} label="error: not imported" tone="err" />
          </div>

          <Tabs preview={preview} tab={tab} onTab={setTab} />

          <AlreadyOnListChoice
            names={preview.alreadyOnList ?? []}
            side={short}
            newCount={summary.placesToClaim - listedRows}
            totalCount={summary.placesToClaim}
            addAnyway={addAnyway}
            onChange={setAddAnyway}
          />

          <p className="mt-4 m-0 text-[13.5px] text-muted">
            One rule everywhere: a duplicate or unusable callsign never drops the player. It is
            marked, and the send to Tracking waits until every callsign on {short} is unique and
            storable.
          </p>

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
                  Email the {summary.newWithEmail} new players the {short} link now
                </span>
                <span className="mt-0.5 block text-[12.5px] text-muted">
                  Off by default. They confirm their email, then they are in.
                </span>
              </span>
            </label>
          )}

          <Footer
            left={
              <>
                <Button variant="ghost" onClick={() => { setStep('match') }}>Back</Button>
                {summary.errors > 0 && (
                  <span className="text-[13px] text-muted">
                    {summary.errors} {summary.errors === 1 ? 'row' : 'rows'} with an error{' '}
                    {summary.errors === 1 ? 'is' : 'are'} skipped
                  </span>
                )}
              </>
            }
            right={
              <>
                <Button variant="ghost" onClick={() => navigate(`/plans/${planId}/roster`)}>Cancel</Button>
                <Button disabled={busy} onClick={() => void commit()}>
                  Add {adding}, update {summary.updatesAndMergedRepeats}
                </Button>
              </>
            }
          />
        </>
      )}

      {step === 'done' && result && (
        <Card className="mt-6 p-6" data-testid="import-done">
          <h2 className="m-0 flex items-center gap-2 text-[18px] font-bold">
            <Check size={18} aria-hidden className="text-ok" /> Imported
          </h2>
          <p className="mt-2 m-0 text-[14px]">
            {result.added} added · {result.updated} updated · {result.placesToClaim} places to claim.
          </p>
          {(result.skipped ?? []).length > 0 && (
            <p className="mt-1 m-0 text-[13.5px] text-muted" data-testid="import-skipped">
              Already on the list, not added again: {result.skipped.join(', ')}.
            </p>
          )}
          <p className="mt-1 m-0 text-[13.5px] text-muted">
            {result.emailed > 0
              ? `The ${short} link is on its way to ${result.emailed} ${result.emailed === 1 ? 'player' : 'players'}.`
              : 'Nobody was emailed. Share the link when you are ready.'}
          </p>
          <ClaimLinks links={result.links} />
          <Button className="mt-4" onClick={() => navigate(`/plans/${planId}/roster`)}>Back to the roster</Button>
        </Card>
      )}
    </main>
  )
}

function Footer({ left, right }: { left: React.ReactNode; right: React.ReactNode }) {
  return (
    <div className="mt-8 flex flex-wrap items-center justify-between gap-3 border-t border-line pt-5">
      <div className="flex items-center gap-3">{left}</div>
      <div className="flex items-center gap-3">{right}</div>
    </div>
  )
}

function Tile({ n, label, tone }: { n: number; label: string; tone: 'ok' | 'link' | 'warn' | 'err' }) {
  return (
    <div
      className={cn(
        'rounded-card border p-4',
        tone === 'ok' && 'border-ok-line bg-ok-bg',
        tone === 'link' && 'border-info-line bg-info-bg',
        tone === 'warn' && 'border-warn-line bg-warn-bg',
        tone === 'err' && 'border-err-line bg-err-bg',
      )}
    >
      <p className={cn('m-0 text-[28px] font-bold leading-none',
        tone === 'ok' && 'text-ok', tone === 'link' && 'text-link',
        tone === 'warn' && 'text-warn', tone === 'err' && 'text-err')}>{n}</p>
      <p className="mt-2 m-0 text-[13px]">{label}</p>
    </div>
  )
}

/** One row of the Check table: where it came from, who it is, and what happens to it. */
interface CheckRow {
  row: number
  name: string
  email: string
  callsign: string
  what: string
  marked: boolean
}

function rowsFor(preview: ImportPreview, tab: TabId): CheckRow[] {
  const fromPlayer = (p: PlayerRow, what: string, marked = false): CheckRow => ({
    row: p.sourceRows[0] ?? 0,
    name: p.name ?? '—',
    email: p.email ?? '—',
    callsign: p.callsign ?? '—',
    what,
    marked,
  })

  if (tab === 'errors') {
    const issues: RowIssue[] = [...preview.issues, ...preview.players.flatMap((p) => p.issues)]
      .filter((i) => !i.stillImported)
    return issues.map((i) => ({ row: i.sourceRow, name: '—', email: '—', callsign: '—', what: i.message, marked: false }))
  }

  if (tab === 'callsigns') {
    const out: CheckRow[] = []
    for (const p of preview.players) {
      const issue = p.issues.find((i) => i.kind === 'DuplicateCallsign' || i.kind === 'UnstorableCallsign')
      if (issue) out.push(fromPlayer(p, issue.message, true))
    }
    return out
  }

  if (tab === 'updates') {
    return preview.players
      .filter((p) => p.sourceRows.length > 1 || p.issues.some((i) => i.kind === 'MergedRepeat'))
      .map((p) => fromPlayer(p, p.sourceRows.length > 1
        ? `Rows ${p.sourceRows.join(' and ')} are the same player, kept once.`
        : 'Updates a player already on the side.'))
  }

  return preview.players
    .filter((p) => !p.issues.some((i) => !i.stillImported))
    .map((p) => fromPlayer(p, p.isPlaceToClaim ? 'No email: becomes a place to claim.' : 'Imported.'))
}

function Tabs({
  preview, tab, onTab,
}: {
  preview: ImportPreview
  tab: TabId
  onTab: (t: TabId) => void
}) {
  const counts = useMemo(() => ({
    callsigns: rowsFor(preview, 'callsigns').length,
    errors: rowsFor(preview, 'errors').length,
    updates: rowsFor(preview, 'updates').length,
    new: rowsFor(preview, 'new').length,
  }), [preview])

  const rows = useMemo(() => rowsFor(preview, tab), [preview, tab])

  const TABS: { id: TabId; label: string; count: number }[] = [
    { id: 'callsigns', label: 'Callsigns to fix', count: counts.callsigns },
    { id: 'errors', label: 'Errors', count: counts.errors },
    { id: 'updates', label: 'Updates', count: counts.updates },
    { id: 'new', label: 'New', count: counts.new },
  ]

  return (
    <>
      <nav className="mt-6 flex flex-wrap gap-x-6 gap-y-2 border-b border-line" aria-label="What happens to each row">
        {TABS.map((t) => (
          <button
            key={t.id}
            type="button"
            data-testid={`check-tab-${t.id}`}
            onClick={() => { onTab(t.id) }}
            className={cn('pb-2 text-[14px]',
              tab === t.id ? 'border-b-2 border-button font-semibold text-fg' : 'border-b-2 border-transparent text-muted hover:text-fg')}
          >
            {t.label} <span className="ml-1 text-[12px] text-muted">{t.count}</span>
          </button>
        ))}
      </nav>

      <Card className="mt-4 relative overflow-x-auto p-0">
        <table className="w-full min-w-[760px] border-collapse text-left">
          <thead>
            <tr className="border-b border-line text-[11.5px] uppercase tracking-wider text-muted">
              <th className="px-4 py-3 font-semibold">Row</th>
              <th className="px-4 py-3 font-semibold">Name</th>
              <th className="px-4 py-3 font-semibold">Email</th>
              <th className="px-4 py-3 font-semibold">Callsign</th>
              <th className="px-4 py-3 font-semibold">What happens</th>
            </tr>
          </thead>
          <tbody data-testid="check-rows">
            {rows.slice(0, 50).map((r, i) => (
              <tr key={`${String(r.row)}-${String(i)}`} className="border-b border-line last:border-0">
                <td className="px-4 py-3 font-mono text-[13px] text-muted">{r.row}</td>
                <td className="px-4 py-3 text-[14px] font-medium">{r.name}</td>
                <td className="px-4 py-3 text-[13.5px] text-muted">{r.email}</td>
                <td className={cn('px-4 py-3 font-mono text-[13px]', r.marked ? 'text-warn' : 'text-muted')}>
                  {r.callsign}
                </td>
                <td className="px-4 py-3 text-[13.5px]">{r.what}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </Card>

      {rows.length === 0 && (
        <p className="mt-3 m-0 text-[13.5px] text-muted">Nothing in this list.</p>
      )}
      {rows.length > 50 && (
        <p className="mt-3 m-0 text-[13.5px] text-muted">
          The first 50 of {rows.length} are shown. All of them are imported.
        </p>
      )}
    </>
  )
}

function Stepper({ step }: { step: Step }) {
  const at = STEPS.findIndex((s) => s.id === step)
  return (
    <ol className="mt-6 flex flex-wrap items-center gap-3" data-testid="import-stepper">
      {STEPS.map((s, i) => (
        <li key={s.id} className="flex min-w-0 flex-1 items-center gap-3">
          {i < at ? (
            <span className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-ok text-bg">
              <Check size={16} aria-hidden />
              <span className="sr-only">{s.label}, done</span>
            </span>
          ) : (
            <span
              aria-current={i === at ? 'step' : undefined}
              className={cn('grid h-7 w-7 shrink-0 place-items-center rounded-full text-[13px] font-bold',
                i === at ? 'bg-button text-white' : 'bg-raised text-muted')}
            >
              {i + 1}
            </span>
          )}
          <span className={cn('truncate text-[14px]', i === at ? 'font-semibold' : 'text-muted')}>{s.label}</span>
          {i < STEPS.length - 1 && (
            <span className={cn('hidden h-px flex-1 sm:block', i < at ? 'bg-ok' : 'bg-line')} aria-hidden />
          )}
        </li>
      ))}
    </ol>
  )
}
