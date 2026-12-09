import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, BookOpen, Check, Circle, Clock, Flag, Hourglass, Info, ListOrdered, Map as MapIcon, Minus, QrCode, RotateCw, Shield, Smartphone, Users, X, XCircle, type LucideIcon } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { MarkTracker } from '@/components/MarkTracker'
import { ApiError, del, get, post, put, type MergePreview, type OwnedGame, type SendCheck, type SendCheckRow, type SendJobView, type SendScheduleView, type SendStepView, type TrackingRunnersSetting, type TrackingRunnersView } from '@/lib/api'
import { cn } from '@/lib/utils'

const PREVIEW_ICON: Record<string, LucideIcon> = {
  game: Flag,
  start: Clock,
  coLeaders: Shield,
  roster: Users,
  map: MapIcon,
  briefing: BookOpen,
  runners: Smartphone,
  firstOrder: ListOrdered,
  emails: QrCode,
}

/** Tracking's help page "Download the map before you go" (T7). Same origin, outside Planning's /plan basename. */
const HELP_DOWNLOAD_MAP = '/airsoft/help/download-map'

const STATE_ICON = {
  ok: { Icon: Check, className: 'text-ok', label: 'Ready' },
  warn: { Icon: AlertTriangle, className: 'text-warn', label: 'To look at' },
  fail: { Icon: XCircle, className: 'text-err', label: 'Fix before sending' },
} as const

/**
 * G01, the send check and preview (#1050). The left column says what must be right (required rows, each
 * ok or failing) and what is worth a look (recommended rows); the right column says what BLUFOR Tracking's
 * game will get and what stays in Planning.
 *
 * Everything here is the server's answer (`SendCheckService`): the rows, the counts and the wording. The
 * same answer draws the readiness bar on My plans and feeds the assistant's `get_send_readiness`, so the
 * three cannot disagree. A failing required row blocks the send; a row to look at does not.
 *
 * "Continue" is drawn and stays off: the confirm step it opens (G02) is a later issue, and a button that
 * did nothing would be worse than one that says it is not open.
 */
export function SendPage() {
  const { planId = '' } = useParams()
  // A send that exists (running, stopped or done) is what this page is about; the check is for a side not sent yet (G04 or G01).
  const job = useQuery({
    queryKey: ['send-job', planId],
    queryFn: () => get<SendJobView | undefined>(`/plans/${planId}/send`).then((j) => j ?? null),
    enabled: !!planId,
    // A scheduled send is polled slowly: the scheduler moves it to queued at its time, or puts it on hold.
    refetchInterval: (q) => (q.state.data && (q.state.data.state === 'queued' || q.state.data.state === 'running') ? 2000 : q.state.data?.state === 'scheduled' ? 30000 : false),
  })
  if (job.data) return <SendProgress planId={planId} job={job.data} />
  if (job.isLoading) return <div className="h-40" aria-busy="true" aria-label="Loading the send" data-testid="send-loading" />
  return <SendCheckPage planId={planId} />
}

function SendCheckPage({ planId }: { planId: string }) {
  const check = useQuery({ queryKey: ['send-check', planId], queryFn: () => get<SendCheck>(`/plans/${planId}/send/check`), enabled: !!planId })
  // A person's own games live in Tracking, so this asks it with their session. Failing must not hide the check.
  const games = useQuery({
    queryKey: ['send-games', planId],
    queryFn: () => get<{ games: OwnedGame[] }>(`/plans/${planId}/send/games`),
    enabled: !!planId,
    retry: false,
  })
  const [into, setInto] = useState('new')
  const [when, setWhen] = useState<'now' | 'evening'>('evening')
  const [confirming, setConfirming] = useState(false)

  if (check.isError) {
    const noAccess = check.error instanceof ApiError && (check.error.status === 403 || check.error.status === 404)
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6">
        <Note tone="error">{noAccess ? 'Only the faction leader and co-leaders can send the side.' : 'The check could not be loaded. Try again in a moment.'}</Note>
      </main>
    )
  }
  if (!check.data) return <div className="h-40" aria-busy="true" aria-label="Loading the check" data-testid="send-loading" />

  const c = check.data
  const side = c.heading.shortName
  const blocked = c.required.filter((r) => r.state === 'fail').length

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="send-page">
      <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">Send {side} to BLUFOR Tracking</h1>
      <p className="mt-2 max-w-[680px] text-[15px] text-muted">
        Creates {side}&rsquo;s game in BLUFOR Tracking from this plan. Only {side} is sent. Players play there, also without signal.
      </p>

      <div className="mt-6 grid gap-4 lg:grid-cols-[1.1fr_1fr]">
        <Card className="p-5 md:p-6" data-testid="check">
          <h2 className="m-0 text-[18px] font-bold">Check</h2>
          <p className="m-0 mt-1 text-[13.5px] text-muted" data-testid="readiness-text">{c.readiness.text}</p>

          <Group title="Required" rows={c.required} planId={planId} />
          {c.recommended.length > 0 && <Group title="Recommended" rows={c.recommended} planId={planId} />}

          <RunnersSetting planId={planId} side={side} />

          <div role="radiogroup" aria-labelledby="send-into" className="mt-6 border-t border-line pt-5">
            <h3 id="send-into" className="m-0 mb-2 text-[16px] font-bold">Send into</h3>
            <Radio name="into" checked={into === 'new'} onChange={() => setInto('new')}>
              A new Tracking game
            </Radio>
            {games.data?.games.map((g) => (
              <div key={g.id}>
                <Radio name="into" checked={into === g.id} onChange={() => setInto(g.id)}>
                  A Tracking game you own: {g.name} ({shortDate(g.startsAt)})
                </Radio>
                <MergePanel planId={planId} game={g} />
              </div>
            ))}
            {games.isError && (
              <p className="mt-1 text-[13px] text-muted" data-testid="games-error">
                Your Tracking games could not be loaded, so only a new game is offered.
              </p>
            )}
          </div>

          <div role="radiogroup" aria-labelledby="send-when" className="mt-5">
            <h3 id="send-when" className="m-0 mb-2 text-[16px] font-bold">When</h3>
            <div className="flex flex-wrap gap-x-6 gap-y-1">
              <Radio name="when" checked={when === 'now'} onChange={() => setWhen('now')}>
                Now
              </Radio>
              <Radio name="when" checked={when === 'evening'} onChange={() => setWhen('evening')}>
                The evening before, 18:00 (moves with the date)
              </Radio>
            </div>
          </div>

          <Button className="mt-6 w-full" disabled={blocked > 0} onClick={() => setConfirming(true)} data-testid="continue" title={blocked > 0 ? 'Fix the required rows first' : undefined}>
            Continue
          </Button>
          <p className="m-0 mt-2 text-center text-[13px] text-muted" data-testid="continue-note">
            {blocked > 0
              ? `Fix ${blocked === 1 ? 'the 1 required row' : `the ${blocked} required rows`} marked above first.`
              : 'Everything required is ready.'}
          </p>
        </Card>

        <div className="flex flex-col gap-4">
          <Card className="p-5 md:p-6" data-testid="preview">
            <h2 className="m-0 text-[18px] font-bold">What {side}&rsquo;s game in BLUFOR Tracking gets</h2>
            <ul className="m-0 mt-3 list-none p-0">
              {c.preview.map((p) => {
                const Icon = PREVIEW_ICON[p.key] ?? Info
                return (
                  <li key={p.key} className="flex gap-3 border-t border-line py-3 first:border-t-0 first:pt-0">
                    <span className="grid h-9 w-9 shrink-0 place-items-center rounded-control bg-raised text-fg">
                      <Icon size={18} aria-hidden />
                    </span>
                    <div>
                      <div className="text-[15px] font-semibold">{p.title}</div>
                      <div className="text-[13.5px] text-muted">{p.detail}</div>
                    </div>
                  </li>
                )
              })}
            </ul>
          </Card>

          <Card className="border-line bg-bg p-5" data-testid="not-sent">
            <div className="text-[11.5px] font-bold uppercase tracking-wider text-muted">Not sent</div>
            <p className="m-0 mt-2 text-[14px] text-muted">
              Tracking gets each player&rsquo;s email to match their account. Never sent:{' '}
              {c.notSent.map((n) => n.label.toLowerCase()).join(', ')}.
            </p>
            {c.notSent.some((n) => n.detail) && (
              <ul className="m-0 mt-3 list-none border-t border-line p-0 pt-3 text-[13.5px]" data-testid="held-back">
                {c.notSent.filter((n) => n.detail).map((n) => (
                  <li key={n.key}>
                    <span className="font-semibold">{n.label}:</span> <span className="text-muted">{n.detail}</span>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>
      </div>
      {confirming && <ConfirmSend planId={planId} check={c} into={into} when={when} onClose={() => setConfirming(false)} />}
    </main>
  )
}

/**
 * G02: confirm the send. "Send Raven on Fri Dec 11, 18:00?" for the evening before (the time moves with
 * the date), "Send Raven now?" otherwise. The reminder box is off until the sender ticks it. Nothing
 * leaves Planning until this button is pressed, and the server says in words when sending is not open.
 */
function ConfirmSend({ planId, check, into, when, onClose }: { planId: string; check: SendCheck; into: string; when: 'now' | 'evening'; onClose: () => void }) {
  const qc = useQueryClient()
  const [remind, setRemind] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const side = check.heading.shortName
  const evening = check.heading.eveningLabel
  const later = when === 'evening'
  // The server refuses a schedule it cannot honour (no start yet, the evening has passed). Say so before the press.
  const cannotLater = later && (!evening || check.heading.eveningPassed)
  const time = evening?.split(', ')[1] ?? ''

  async function go() {
    setError(null)
    setBusy(true)
    try {
      const job = await post<SendJobView>(`/plans/${planId}/send`, { into, when, remindPlayers: later && remind })
      qc.setQueryData(['send-job', planId], job)
      onClose()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'The send did not start. Nothing was sent.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-black/60 px-4 py-10">
      <div role="dialog" aria-modal="true" aria-labelledby="g02-title" className="w-full max-w-[640px] rounded-dialog border border-line bg-panel p-6" data-testid="confirm-dialog">
        <div className="flex items-start justify-between gap-4">
          <h2 id="g02-title" className="m-0 text-[22px] font-bold">{later ? `Send ${side} on ${evening ?? 'the evening before'}?` : `Send ${side} now?`}</h2>
          <button type="button" onClick={onClose} aria-label="Close" className="text-muted hover:text-fg">
            <X size={20} />
          </button>
        </div>
        <p className="mb-0 mt-2 text-[15px] text-muted">
          {later
            ? `At ${time} BLUFOR creates ${side}'s game in Tracking with your account (the time moves with the date). Players get our email after every part arrived.`
            : `BLUFOR creates ${side}'s game in Tracking now, with your account. Players get our email after every part arrived.`}
        </p>

        <Note tone="info" className="mt-4">
          <strong>Players must download the map in Tracking.</strong> There is little signal at the field. BLUFOR Planning is online only; the offline map, roster and Event briefing live in BLUFOR Tracking.
          {/* Tracking's help page (T7, #1060) sits beside Planning at the site root, not under the /plan basename,
              so a plain <a> to an absolute path, not a router Link. The first order carries the same address. */}
          <a href={HELP_DOWNLOAD_MAP} target="_blank" rel="noreferrer" className="mt-2 block font-semibold underline" data-testid="help-download-map">
            Help page: download the map before you go
          </a>
        </Note>

        <h3 className="m-0 mt-5 text-[16px] font-bold">Players get</h3>
        <ul className="m-0 mt-2 list-disc pl-5 text-[14.5px]">
          <li>Our email: App Store and Google Play links, sign in with this email</li>
          <li>The first order in {side}&rsquo;s game: &ldquo;Download the event map before you drive out&rdquo;, with a link to the help page</li>
        </ul>
        {later && (
          <label className="mt-3 flex items-start gap-3 text-[14.5px]">
            <input type="checkbox" checked={remind} onChange={(e) => setRemind(e.target.checked)} className="mt-1 h-4 w-4" data-testid="remind" />
            <span>A reminder at 20:00 the night before: download the map</span>
          </label>
        )}

        <h3 className="m-0 mt-5 text-[16px] font-bold">After sending</h3>
        <p className="m-0 mt-1 text-[14px] text-muted">
          You keep planning here. Changes reach Tracking only when you send them (Send update). The apps pick them up the next time they check in.
        </p>

        {cannotLater && (
          <Note tone="error" className="mt-4">
            {evening ? 'The evening before has passed. Go back and choose Now.' : 'Set the game start and time zone first. Then you can send for the evening before.'}
          </Note>
        )}
        {error && <Note tone="error" className="mt-4">{error}</Note>}

        <div className="mt-6 flex justify-end gap-3">
          <Button variant="ghost" onClick={onClose} data-testid="back">Back</Button>
          <Button onClick={go} disabled={busy || cannotLater} data-testid="confirm-send">{later ? `Schedule for ${time || 'the evening before'}` : 'Send now'}</Button>
        </div>
      </div>
    </div>
  )
}

function Group({ title, rows, planId }: { title: string; rows: SendCheckRow[]; planId: string }) {
  return (
    <section className="mt-5" aria-label={title}>
      <h3 className="m-0 mb-1 text-[11.5px] font-bold uppercase tracking-wider text-muted">{title}</h3>
      <ul className="m-0 list-none p-0">
        {rows.map((r) => (
          <Row key={r.key} row={r} planId={planId} />
        ))}
      </ul>
    </section>
  )
}

function Row({ row, planId }: { row: SendCheckRow; planId: string }) {
  const { Icon, className, label } = STATE_ICON[row.state]
  return (
    <li className="flex gap-3 border-t border-line py-3 first:border-t-0" data-testid={`row-${row.key}`} data-state={row.state}>
      <Icon size={18} aria-label={label} className={cn('mt-0.5 shrink-0', className)} />
      <div className="min-w-0 flex-1">
        <div className="text-[15px] font-semibold">{row.title}</div>
        <div className="text-[13.5px] text-muted">{row.detail}</div>
        {row.items.length > 0 && (
          <div className="mt-1 text-[13px] text-muted" data-testid={`items-${row.key}`}>
            {row.items.join(' · ')}
          </div>
        )}
      </div>
      {row.actionLabel && row.actionPath && (
        <Link to={`/plans/${planId}/${row.actionPath}`} className="shrink-0 self-start text-[14px] text-link hover:underline">
          {row.actionLabel}
        </Link>
      )}
    </li>
  )
}

/**
 * "Preview the roster merge" (Q23, #1053): what a send into this game does to the people already in it.
 * The numbers are the server's, from the same merge the send runs, so they are the numbers the send
 * then gives. It asks Tracking, so it waits for the click.
 */
function MergePanel({ planId, game }: { planId: string; game: OwnedGame }) {
  const [open, setOpen] = useState(false)
  const merge = useQuery({
    queryKey: ['send-merge', planId, game.id],
    queryFn: () => get<MergePreview>(`/plans/${planId}/send/games/${game.id}/merge`),
    enabled: open,
    retry: false,
  })
  const m = merge.data
  const people = (n: number) => `${n} ${n === 1 ? 'player' : 'players'}`
  return (
    <div className="ml-6">
      <button type="button" className="cursor-pointer border-0 bg-transparent p-0 text-[14px] text-link" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        {open ? 'Hide the roster merge' : 'Preview the roster merge'}
      </button>
      {open && (
        <div className="mt-2 rounded-control border border-line p-3 text-[14px]" data-testid={`merge-${game.id}`} aria-live="polite">
          {merge.isLoading && <p className="m-0 text-muted">Reading the game in Tracking.</p>}
          {merge.isError && <p className="m-0 text-muted">The roster of that game could not be read. Try again in a moment.</p>}
          {m && (
            <>
              <ul className="m-0 list-none p-0">
                <li data-testid="merge-added">{people(m.added)} added</li>
                <li data-testid="merge-updated">{people(m.updated)} changed (callsign, unit or role)</li>
                <li data-testid="merge-unchanged">{people(m.unchanged)} already right</li>
                {m.keptHigherRole > 0 && <li data-testid="merge-kept">Keeping a higher role from Tracking: {m.keptHigherRole}</li>}
                {m.onlyInTracking > 0 && <li data-testid="merge-only">Only in Tracking, left as they are: {m.onlyInTracking}</li>}
              </ul>
              <p className="m-0 mt-2 text-muted">Your own row is not changed. Nobody gets a lower role.</p>
              {m.problems.length > 0 && (
                <p className="m-0 mt-2 text-err" data-testid="merge-problems">Fix before sending: {m.problems.join(' ')}</p>
              )}
            </>
          )}
        </div>
      )}
    </div>
  )
}

const RUNNERS: { value: TrackingRunnersSetting; label: string; hint: string }[] = [
  { value: 'everyPlayer', label: 'Every player', hint: 'Everyone gets the app email.' },
  { value: 'onePerSquad', label: 'At least one per squad', hint: 'Squad leaders, and anyone you mark as a tracker.' },
  { value: 'leadersOnly', label: 'Leaders only', hint: 'Squad leaders and up.' },
]

/**
 * "Who runs BLUFOR Tracking on this side?" (#1207). The leaders choose it for each side and can change it.
 * It decides who gets the app email and how G03 counts. The server owns the value; this row only asks.
 */
function RunnersSetting({ planId, side }: { planId: string; side: string }) {
  const qc = useQueryClient()
  const [error, setError] = useState<string | null>(null)
  const runners = useQuery({ queryKey: ['send-runners', planId], queryFn: () => get<TrackingRunnersView>(`/plans/${planId}/send/tracking-runners`), enabled: !!planId })
  const mark = useMutation({
    mutationFn: (a: { id: string; isTracker: boolean }) => put<TrackingRunnersView>(`/plans/${planId}/send/trackers/${a.id}`, { isTracker: a.isTracker }),
    onSuccess: async (view) => { setError(null); qc.setQueryData(['send-runners', planId], view); await qc.invalidateQueries({ queryKey: ['send-check', planId] }) },
    onError: (e) => setError(e instanceof ApiError ? e.message : 'The mark did not save. Try again.'),
  })
  async function choose(setting: TrackingRunnersSetting) {
    setError(null)
    try {
      qc.setQueryData(['send-runners', planId], await put<TrackingRunnersView>(`/plans/${planId}/send/tracking-runners`, { setting }))
      await qc.invalidateQueries({ queryKey: ['send-check', planId] })
    } catch (e) {
      setError(e instanceof ApiError ? e.message : 'The setting did not save. Try again.')
    }
  }
  return (
    <div role="radiogroup" aria-labelledby="send-runners" className="mt-6 border-t border-line pt-5" data-testid="runners">
      <h3 id="send-runners" className="m-0 mb-1 text-[16px] font-bold">Who runs BLUFOR Tracking on {side}?</h3>
      <p className="m-0 mb-2 text-[13px] text-muted">The others get the event email, and the app is optional for them.</p>
      {runners.data ? (
        RUNNERS.map((r) => (
          <Radio key={r.value} name="runners" checked={runners.data.setting === r.value} onChange={() => choose(r.value)}>
            {r.label} <span className="text-[13px] text-muted">· {r.hint}</span>
          </Radio>
        ))
      ) : (
        <div className="h-16" aria-busy="true" aria-label="Loading the setting" />
      )}
      {/* Before the send: the send mails each tracker the app links, so this is the time to name them (M1c review M8). */}
      {runners.data?.coverage && runners.data.coverage.squads.some((q) => !q.covered) && (
        <div className="mt-3" data-testid="runners-squads">
          <p className="m-0 mb-1 text-[13px] text-muted">Squads with no tracker yet. Mark a player, and the send mails them the app links.</p>
          <ul className="m-0 list-none p-0 text-[14px]">
            {runners.data.coverage.squads.filter((q) => !q.covered).map((q) => (
              <li key={q.squadId} className="flex flex-wrap items-center gap-2 border-l-[3px] border-warn py-1 pl-3">
                <span className="font-semibold">{q.squad}</span>
                <span className="text-muted">· {q.platoon}</span>
                <MarkTracker q={q} busy={mark.isPending} onMark={(id, isTracker) => mark.mutate({ id, isTracker })} />
              </li>
            ))}
          </ul>
        </div>
      )}
      {error && <p role="alert" className="mt-1 text-[13px] text-err" data-testid="runners-error">{error}</p>}
    </div>
  )
}

function Radio({ name, checked, onChange, children }: { name: string; checked: boolean; onChange: () => void; children: React.ReactNode }) {
  return (
    <label className="flex cursor-pointer items-center gap-2 py-1 text-[15px]">
      <input type="radio" name={name} checked={checked} onChange={onChange} className="h-4 w-4 accent-[var(--color-link)]" />
      <span>{children}</span>
    </label>
  )
}

function shortDate(iso: string) {
  const d = new Date(iso)
  return d.toLocaleString('en-US', { month: 'short', day: 'numeric' })
}

const STEP_ICON = {
  done: { Icon: Check, className: 'text-ok', label: 'Arrived' },
  skipped: { Icon: Minus, className: 'text-muted', label: 'Nothing to send' },
  failed: { Icon: XCircle, className: 'text-err', label: 'Did not arrive' },
  running: { Icon: RotateCw, className: 'animate-spin text-link', label: 'Sending' },
  pending: { Icon: Circle, className: 'text-muted', label: 'Waiting' },
} as const

const time = (iso: string) => new Date(iso).toLocaleTimeString('en-GB', { hour12: false })

/**
 * G04, the send as it goes (#1052): the parts in order, the sending log, and, when a part did not
 * arrive, how to continue. The failed part says what happened in words; "Retry the failed part" runs the
 * same send again from that part, and nothing is made twice (the server reads Tracking back first).
 *
 * Only the person who started the send can retry it, because it runs as them. Anyone else on the staff
 * sees whose it is and is told so, which is also what a second person starting one is told.
 */
function SendProgress({ planId, job }: { planId: string; job: SendJobView }) {
  const qc = useQueryClient()
  const check = useQuery({ queryKey: ['send-check', planId], queryFn: () => get<SendCheck>(`/plans/${planId}/send/check`), enabled: !!planId })
  const side = check.data?.heading.shortName ?? 'the side'
  // The side's name is the check's; wait for it so the heading does not flash "the side".
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const failed = job.steps.filter((s) => s.state === 'failed').length
  if (check.isLoading) return <div className="h-40" aria-busy="true" aria-label="Loading the send" data-testid="send-loading" />
  if (job.state === 'scheduled' && job.schedule) return <ScheduledSend planId={planId} job={job} schedule={job.schedule} side={side} />

  async function retry() {
    setError(null)
    setBusy(true)
    try {
      qc.setQueryData(['send-job', planId], await post<SendJobView>(`/plans/${planId}/send/retry`))
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'The retry did not start. Try again.')
    } finally {
      setBusy(false)
    }
  }

  /* AN UPDATE IS NOT A FIRST SEND (#1290, M8). Its parts may already have moved players in Tracking, and no invite or
   * first order is waiting, so "Players have not been told yet" is false for it. It also has a way out: drop it. */
  const update = job.kind === 'update'
  const partsIn = job.steps.filter((s) => s.state === 'done').length
  async function drop() {
    setError(null)
    setBusy(true)
    try {
      await del(`/plans/${planId}/send/update`)
      qc.setQueryData(['send-job', planId], null)
      qc.invalidateQueries({ queryKey: ['send-changes', planId] })
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'The update was not dropped. Try again.')
    } finally {
      setBusy(false)
    }
  }

  const emailsFailed = job.steps.some((s) => s.key === 'emails' && s.state === 'failed')
  const someEmailed = emailsFailed && job.emailed > 0
  const told = someEmailed ? `${job.emailed === 1 ? '1 player was' : `${job.emailed} players were`} emailed.` : 'Players have not been told yet.'
  const heading =
    update && job.state === 'stopped' ? `${partsIn} of ${job.steps.length} parts are in. The rest is not sent.`
    : update && job.state === 'done' ? `The changes are in ${side}'s game.`
    : job.state === 'stopped' ? `${failed === 1 ? '1 part' : `${failed} parts`} did not arrive. ${told}`
    : job.state === 'done' ? `${side} is in BLUFOR Tracking.`
    : `Sending ${side} to BLUFOR Tracking…`
  const sub =
    update && job.state === 'stopped'
      ? job.mine
        ? 'Retry, or leave it. Parts that arrived stay in Tracking. Nothing is made twice.'
        : `${job.senderName}'s update stopped. ${job.senderName} can retry it${job.canDrop ? ', or you can drop it' : ''}.`
      : job.state === 'stopped'
      ? job.mine
        ? 'Retry the failed part. The invites and the first order go out when every part is in; no game is created twice.'
        : `${job.senderName}'s send stopped on a part that did not arrive. ${job.senderName} can retry it.`
      : job.state === 'done'
        ? 'Every part arrived.'
        : 'You can leave this page. The send keeps going.'

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="send-progress">
      <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">Send {side} to BLUFOR Tracking</h1>

      <div className="mt-6 grid gap-6 lg:grid-cols-[1fr_300px]">
        <Card className={cn('p-5 md:p-6', job.state === 'stopped' && 'border-warn')} data-testid="send-card" data-state={job.state}>
          <div className="flex gap-4">
            <div className={cn('grid h-12 w-12 shrink-0 place-items-center rounded-note', job.state === 'stopped' ? 'bg-warn-bg text-warn' : job.state === 'done' ? 'bg-ok-bg text-ok' : 'bg-raised text-link')}>
              {job.state === 'stopped' ? <AlertTriangle size={24} aria-hidden /> : job.state === 'done' ? <Check size={24} aria-hidden /> : <RotateCw size={24} className="animate-spin" aria-hidden />}
            </div>
            <div>
              <h2 className="m-0 text-[20px] font-bold leading-snug" data-testid="send-heading">{heading}</h2>
              <p className="m-0 mt-1 text-[14.5px] text-muted" data-testid="send-sub">{sub}</p>
            </div>
          </div>

          <ul className="m-0 mt-5 list-none p-0" data-testid="send-parts">
            {job.steps.map((s) => (
              <PartRow key={s.key} step={s} />
            ))}
          </ul>

          {job.state === 'stopped' && (
            <div className="mt-6 flex flex-wrap items-center gap-4">
              {job.canRetry && (
                <Button onClick={retry} disabled={busy} data-testid="retry">
                  <RotateCw size={16} aria-hidden /> Retry the failed part
                </Button>
              )}
              {job.canDrop && (
                <Button variant="ghost" onClick={drop} disabled={busy} data-testid="drop-update">Drop this update</Button>
              )}
              <span className="text-[13.5px] text-muted">
                {!job.canRetry
                  ? 'Only the person who started the send can retry it, because it runs as them.'
                  : update ? 'Dropping it frees the send lock. The changes stay on the list.'
                  : someEmailed ? 'A retry mails only the players who have no email yet. Nobody is mailed twice.'
                  : 'Players have not seen anything yet, so they do not need to download again.'}
              </span>
            </div>
          )}
          {error && <Note tone="error" className="mt-4">{error}</Note>}
        </Card>

        <aside aria-label="Sending log">
          <h2 className="m-0 text-[17px] font-bold">Sending log</h2>
          <ol className="m-0 mt-3 list-none p-0 font-mono text-[12.5px] text-muted" data-testid="send-log">
            {job.log.map((l, i) => (
              <li key={i} className="flex gap-3 py-0.5">
                <time dateTime={l.at}>{time(l.at)}</time>
                <span>{l.text}</span>
              </li>
            ))}
          </ol>
        </aside>
      </div>
    </main>
  )
}

/**
 * G02b: a send that waits for its time, or is on hold. "Until then your edits go in automatically": the send
 * reads the plan when it runs, so there is nothing to send twice. On hold means the required check failed;
 * it clears by itself when the row passes again, so the page says what to fix and offers no override.
 * Send now is for the sender only (the send runs as them) and is off while the send is on hold.
 */
function ScheduledSend({ planId, job, schedule, side }: { planId: string; job: SendJobView; schedule: SendScheduleView; side: string }) {
  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="send-scheduled">
      <HoldBanner planId={planId} schedule={schedule} className="mb-5" />
      <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">{side}</h1>
      <ScheduledSendCard planId={planId} job={job} schedule={schedule} side={side} />
    </main>
  )
}

/** G02b's "on hold" banner. The board puts it on top of the page; the Overview shows it too (#1369). Nothing while the send only waits. */
export function HoldBanner({ planId, schedule, className }: { planId: string; schedule: SendScheduleView; className?: string }) {
  if (schedule.holdReason === null) return null
  const needsSender = schedule.holdRow === 'sender'
  return (
    <div className={cn('flex items-center gap-3 rounded-note border border-warn bg-warn-bg px-4 py-3 text-[14.5px]', className)} role="status" data-testid="hold-banner">
      <Hourglass size={18} className="shrink-0 text-warn" aria-hidden />
      <span className="flex-1 font-semibold">On hold: {schedule.holdReason}</span>
      {!needsSender && schedule.holdRow && (
        <Link to={`/plans/${planId}/${schedule.holdRow === 'tileTest' ? 'map' : 'send'}`} className="rounded-control bg-link px-4 py-1.5 text-[14px] font-bold text-ink no-underline">
          Fix it
        </Link>
      )}
    </div>
  )
}

/** G02b's "Sending … to BLUFOR Tracking" card: the time, the hold, and Change time, Send now and Cancel sending. The send page and the Overview (#1369) both show it. */
export function ScheduledSendCard({ planId, job, schedule, side }: { planId: string; job: SendJobView; schedule: SendScheduleView; side: string }) {
  const qc = useQueryClient()
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [editing, setEditing] = useState(false)
  const [picked, setPicked] = useState('')
  const held = schedule.holdReason !== null
  const needsSender = schedule.holdRow === 'sender'
  const zone = schedule.zone ? ZONE_WORDS[schedule.zone] ?? schedule.zone : null

  async function act(work: () => Promise<SendJobView | void>, failure: string) {
    setError(null)
    setBusy(true)
    try {
      const next = await work()
      if (next) qc.setQueryData(['send-job', planId], next)
      else await qc.invalidateQueries({ queryKey: ['send-job', planId] })
      setEditing(false)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : failure)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Card className="mt-5 max-w-[640px] p-5 md:p-6" data-testid="send-card" data-state={held ? 'hold' : 'scheduled'}>
      <h2 className="m-0 text-[18px] font-bold">Sending {side} to BLUFOR Tracking</h2>
      <p className="m-0 mt-2 text-[15px]" data-testid="scheduled-line">
        {schedule.dueLabel}{zone ? ` (${zone} time)` : ''} · scheduled by {schedule.scheduledBy}
        {schedule.followsDate ? '. The time moves with the event date.' : ''}
      </p>
      <p className="m-0 mt-2 text-[13.5px] text-muted">Until then your edits go in automatically; nothing needs to be sent twice.</p>
      {schedule.remindPlayers && <p className="m-0 mt-2 text-[13.5px] text-muted">A reminder to download the map goes to players at 20:00 the night before.</p>}

      {held && (
        <div className="mt-4 rounded-note border border-err bg-err-bg p-3.5 text-[14px]" data-testid="hold-detail">
          <div className="font-semibold">{needsSender ? 'The send needs its sender' : 'A required check failed'}</div>
          <div className="mt-1 text-muted">{needsSender ? 'It runs with the sender’s own Tracking access. The sender confirms below.' : 'The send goes on by itself when the check passes again. We emailed the sender.'}</div>
        </div>
      )}

      {editing && (
        <div className="mt-4 flex flex-wrap items-end gap-3" data-testid="time-editor">
          <label className="text-[13.5px]">
            <span className="mb-1 block text-muted">New time (plan clock)</span>
            <input type="datetime-local" value={picked} onChange={(e) => setPicked(e.target.value)} className="h-10 rounded-control border border-control bg-ink px-3 text-[15px] text-fg" data-testid="time-input" />
          </label>
          <Button disabled={busy || !picked} onClick={() => act(() => put<SendJobView>(`/plans/${planId}/send/schedule`, { when: picked }), 'The time did not change.')} data-testid="time-save">Save time</Button>
          <Button variant="ghost" disabled={busy} onClick={() => act(() => put<SendJobView>(`/plans/${planId}/send/schedule`, { when: 'evening' }), 'The time did not change.')}>The evening before</Button>
        </div>
      )}

      <div className="mt-5 flex flex-wrap gap-3">
        {needsSender && job.mine && (
          <Button disabled={busy} onClick={() => act(() => post<SendJobView>(`/plans/${planId}/send/schedule/confirm-sender`), 'The send did not change hands.')} data-testid="confirm-sender">
            Send as me
          </Button>
        )}
        <Button variant="ghost" onClick={() => setEditing((e) => !e)} data-testid="change-time">Change time</Button>
        <Button
          variant="ghost"
          disabled={busy || held || !job.mine}
          title={!job.mine ? `Only ${job.senderName} can send this now, because it runs as them.` : held ? 'The send is on hold.' : undefined}
          onClick={() => act(() => post<SendJobView>(`/plans/${planId}/send/schedule/send-now`), 'The send did not start.')}
          data-testid="send-now"
        >
          Send now
        </Button>
        <Button variant="danger" disabled={busy} onClick={() => act(async () => { await del(`/plans/${planId}/send/schedule`) }, 'The send was not cancelled.')} data-testid="cancel-send">Cancel sending</Button>
      </div>
      {error && <Note tone="error" className="mt-4">{error}</Note>}
    </Card>
  )
}

/** The zone words G02b uses ("Central time"). */
const ZONE_WORDS: Record<string, string> = {
  'America/Chicago': 'Central', 'America/New_York': 'Eastern', 'America/Denver': 'Mountain', 'America/Phoenix': 'Mountain',
  'America/Los_Angeles': 'Pacific', 'America/Anchorage': 'Alaska', 'Pacific/Honolulu': 'Hawaii',
}

function PartRow({ step }: { step: SendStepView }) {
  const { Icon, className, label } = STEP_ICON[step.state]
  const detail =
    step.state === 'failed' ? step.error
    : step.state === 'pending' ? 'Waiting: sent after the parts above'
    : step.state === 'running' ? 'Sending…'
    : step.detail
  return (
    <li className="grid grid-cols-[22px_1fr] gap-x-3 gap-y-1 border-t border-line py-4 first:border-t-0 md:grid-cols-[22px_220px_1fr]" data-testid={`part-${step.key}`} data-state={step.state}>
      <Icon size={18} aria-label={label} className={cn('mt-0.5', className)} />
      <div className="text-[15px] font-semibold">{step.title}</div>
      <div className={cn('col-start-2 text-[14px] md:col-start-auto', step.state === 'failed' ? 'text-err' : 'text-muted')}>{detail}</div>
    </li>
  )
}
