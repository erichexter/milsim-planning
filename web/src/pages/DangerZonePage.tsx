import { useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, X } from 'lucide-react'
import { Button, Card, Input, Note } from '@/components/ui'
import { SettingsTabs } from '@/components/SettingsTabs'
import { del, get, post, type KeepResult, type WithdrawResult, type WithdrawView } from '@/lib/api'

/**
 * Faction settings, Danger zone — board S04 (#1068).
 *
 * Two actions, and both are hard to take back, so each one asks for the side's name before it does anything.
 * Withdraw ends the side's game in Tracking, and Tracking has no way to reopen a game: the dialog says so in
 * the same words as the board. Delete removes the whole plan (#1126), roster included, and only after a side that
 * is in Tracking has been withdrawn. The server
 * decides what is allowed and says why; this page draws that and never works it out on its own.
 */
export function DangerZonePage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const nav = useNavigate()
  const [dialog, setDialog] = useState<'withdraw' | 'delete' | null>(null)
  const [done, setDone] = useState<WithdrawResult | null>(null)
  const key = ['withdraw', planId]

  const { data: v, isError } = useQuery({
    queryKey: key,
    queryFn: () => get<WithdrawView>(`/plans/${planId}/withdraw`),
    enabled: !!planId,
  })

  const refresh = () => {
    void qc.invalidateQueries({ queryKey: key })
    void qc.invalidateQueries({ queryKey: ['overview', planId] })
    void qc.invalidateQueries({ queryKey: ['plans'] })
  }

  if (isError) {
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
        <Note tone="error">The Danger zone could not be loaded.</Note>
      </main>
    )
  }
  if (!v) return <main className="mx-auto h-64 w-full max-w-[1120px] px-4 pt-8" aria-busy="true" />

  return (
    <main data-testid="danger-zone" className="mx-auto flex w-full max-w-[1120px] flex-col gap-6 px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="text-[26px] font-bold tracking-tight">Faction settings</h1>
      <SettingsTabs planId={planId} />

      <Card className="flex max-w-[760px] flex-col gap-3 border-err-line p-5" data-testid="withdraw-card">
        <h2 className="m-0 text-[18px] font-semibold text-err">Withdraw {v.side} from {v.eventName}</h2>

        {v.state === 'inTracking' && (
          <>
            <p className="m-0 text-[14.5px]">{v.side} is in BLUFOR Tracking. Withdrawing:</p>
            <ul className="m-0 flex list-none flex-col gap-2 p-0 text-[14.5px]">
              {[
                `Emails ${v.side}’s ${v.players} players and co-leaders (you edit the message)`,
                `Posts the order “${v.side} is withdrawn” in ${v.side}’s game`,
                `Ends ${v.side}’s game in Tracking. This cannot be undone; nothing is deleted`,
                `Closes ${v.side}’s link and waitlist`,
              ].map((t) => (
                <li key={t} className="flex items-start gap-2.5">
                  <Check size={15} aria-hidden className="mt-1 shrink-0 text-muted" /> {t}
                </li>
              ))}
            </ul>
            <p className="m-0 text-[13px] text-muted">
              Tickets are not refunded here: that is the event&rsquo;s. If the event is cancelled, withdraw {v.side} here.
            </p>
            <div className="flex flex-wrap items-center gap-3">
              <Button variant="danger" onClick={() => setDialog('withdraw')}>Withdraw {v.side}&hellip;</Button>
              <span className="text-[13px] text-muted">You type the side name to confirm.</span>
            </div>
          </>
        )}
        {v.state === 'ended' && (
          <Note tone="info">{v.side} is withdrawn. Its game in BLUFOR Tracking has ended, and its link is closed.</Note>
        )}
        {v.state === 'notSent' && (
          <p className="m-0 text-[14.5px] text-muted">
            {v.side} is not in BLUFOR Tracking yet, so there is no game to end. You can delete the plan below.
          </p>
        )}
        {done && (
          <Note tone={done.emailProblem ? 'warn' : 'info'}>
            The game has ended and {v.side} is withdrawn.
            {done.emailed > 0 && ` ${done.emailed} people are being emailed.`}
            {done.emailProblem && ` The email did not go: ${done.emailProblem}`}
            {!done.orderPosted && ' The order could not be posted in the game.'}
          </Note>
        )}
      </Card>

      <Card className="flex max-w-[760px] flex-col gap-3 p-5" data-testid="delete-card">
        <h2 className="m-0 text-[18px] font-semibold">Delete {v.side}&rsquo;s plan</h2>
        <div>
          <Button variant="danger" disabled={!v.canDelete} onClick={() => setDialog('delete')}>Delete plan&hellip;</Button>
        </div>
        <p className="m-0 text-[13.5px] text-muted" data-testid="delete-reason">
          {v.canDelete
            ? `Removes the plan for good: ${v.players} ${v.players === 1 ? 'player' : 'players'} and everyone on the roster, units, briefing, maps, radio, announcements, activity and uploaded files. A side in Tracking must be withdrawn first. Its game in Tracking stays there. Backups of Planning age out after 14 days.`
            : v.deleteBlockedReason ?? ''}
        </p>
        {v.deletesAt && <Retention planId={planId} deletesAt={v.deletesAt} offered={!!v.keepOffered} isOwner={v.isOwner} onKept={refresh} />}
      </Card>

      {dialog && (
        <ConfirmDialog
          kind={dialog}
          planId={planId}
          view={v}
          onClose={() => setDialog(null)}
          onWithdrawn={(r) => { setDone(r); setDialog(null); refresh() }}
          onDeleted={() => { setDialog(null); void qc.invalidateQueries({ queryKey: ['plans'] }); nav('/plans') }}
        />
      )}
    </main>
  )
}

/**
 * The retention date (#1128). Planning deletes an ended plan 12 months after its end date, and the owner's warning
 * email links here. Keep starts the 12 months again. The server says when to offer it (from the warning on), so
 * this page does not work out the window from the browser's clock.
 */
function Retention({ planId, deletesAt, offered, isOwner, onKept }: {
  planId: string; deletesAt: string; offered: boolean; isOwner: boolean; onKept: () => void
}) {
  const keep = useMutation({ mutationFn: () => post<KeepResult>(`/plans/${planId}/keep`), onSuccess: onKept })
  const at = new Date(deletesAt)
  const day = at.toLocaleDateString(undefined, { year: 'numeric', month: 'long', day: 'numeric' })
  return (
    <div className="flex flex-col gap-2 border-t border-line pt-3" data-testid="retention">
      <p className="m-0 text-[13.5px] text-muted">
        Planning deletes an ended plan 12 months after its end date. This plan is deleted on <strong>{day}</strong>.
      </p>
      {offered && isOwner && (
        <div>
          <Button variant="ghost" disabled={keep.isPending} onClick={() => keep.mutate()}>Keep for 12 more months</Button>
        </div>
      )}
      {offered && !isOwner && <p className="m-0 text-[13px] text-muted">Only the faction leader can keep it.</p>}
      {keep.isError && <Note tone="error">{(keep.error as Error).message}</Note>}
    </div>
  )
}

/**
 * The confirm step for both actions. The button stays off until the typed text equals the side's name, in any
 * case, which is the same rule the server applies (it refuses a wrong name with 400, so a script that skips
 * this page meets it too).
 */
function ConfirmDialog({
  kind, planId, view, onClose, onWithdrawn, onDeleted,
}: {
  kind: 'withdraw' | 'delete'
  planId: string
  view: WithdrawView
  onClose: () => void
  onWithdrawn: (r: WithdrawResult) => void
  onDeleted: () => void
}) {
  const [typed, setTyped] = useState('')
  const [email, setEmail] = useState(true)
  const [message, setMessage] = useState(view.message)
  const [error, setError] = useState<string | null>(null)
  const matches = typed.trim().toLowerCase() === view.side.toLowerCase()

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const run = useMutation({
    mutationFn: async (): Promise<WithdrawResult | null> => {
      if (kind === 'delete') {
        await del<void>(`/plans/${planId}?confirmName=${encodeURIComponent(typed.trim())}`)
        return null
      }
      return post<WithdrawResult>(`/plans/${planId}/withdraw`, { confirmName: typed.trim(), emailPlayers: email, message })
    },
    onSuccess: (r) => (r ? onWithdrawn(r) : onDeleted()),
    onError: (e: Error) => setError(e.message),
  })

  const withdraw = kind === 'withdraw'
  return (
    <>
      <div className="fixed inset-0 z-30 bg-black/60" onClick={onClose} aria-hidden />
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="danger-title"
        data-testid="danger-dialog"
        className="fixed left-1/2 top-1/2 z-40 max-h-[90vh] w-[calc(100vw-24px)] max-w-[560px] -translate-x-1/2 -translate-y-1/2 overflow-y-auto rounded-dialog border border-err-line bg-raised p-5 md:p-6"
      >
        <div className="flex items-start justify-between gap-3">
          <h2 id="danger-title" className="m-0 text-[20px] font-bold">
            {withdraw ? `Withdraw ${view.side}?` : `Delete ${view.side}’s plan?`}
          </h2>
          <button type="button" onClick={onClose} aria-label="Close" className="rounded-control p-1 text-muted hover:text-fg"><X size={20} aria-hidden /></button>
        </div>
        <Note tone="error" className="mt-3">
          {withdraw
            ? 'This cannot be undone. The game in BLUFOR Tracking ends, and Tracking cannot reopen it.'
            : 'This cannot be undone. The plan and everything in it is removed for good: the roster, the files and the records.'}
        </Note>

        {withdraw && (
          <div className="mt-4 flex flex-col gap-3">
            <label className="flex items-start gap-2.5 text-[14px]">
              <input type="checkbox" checked={email} onChange={(e) => setEmail(e.target.checked)} className="mt-1" />
              <span>Email the {view.emails} people on {view.side} who have an address</span>
            </label>
            {email && (
              <label className="flex flex-col gap-1.5 text-[13px] text-muted">
                Message
                <textarea
                  value={message}
                  onChange={(e) => setMessage(e.target.value)}
                  rows={4}
                  maxLength={2000}
                  className="rounded-note border border-line bg-panel p-3 text-[14px] text-fg"
                />
              </label>
            )}
          </div>
        )}

        <label className="mt-4 flex flex-col gap-1.5 text-[13.5px]">
          Type <strong>{view.side}</strong> to confirm
          <Input value={typed} onChange={(e) => setTyped(e.target.value)} autoComplete="off" aria-label="Side name" autoFocus />
        </label>
        {error && <Note tone="error" className="mt-3">{error}</Note>}

        <div className="mt-5 flex flex-wrap justify-end gap-2">
          <Button variant="ghost" onClick={onClose}>Cancel</Button>
          <Button variant="danger" disabled={!matches || run.isPending} onClick={() => { setError(null); run.mutate() }}>
            {withdraw ? `Withdraw ${view.side}` : 'Delete plan'}
          </Button>
        </div>
      </div>
    </>
  )
}
