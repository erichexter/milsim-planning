import { useState } from 'react'
import { useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { MoreHorizontal, UserPlus } from 'lucide-react'
import { Button, Card, Chip, Input, Note } from '@/components/ui'
import { del, get, post, type StaffView, type TakeoverView } from '@/lib/api'
import { useAccount } from '@/hooks/useAccount'
import { SettingsTabs } from '@/components/SettingsTabs'

/**
 * Faction settings, Staff tab — board S03 (#1010).
 *
 * The other tabs (General, Visibility, Danger zone) are not this issue's. The sidebar around the
 * page is #1009's.
 */
export function FactionSettingsPage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const key = ['staff', planId]
  const [email, setEmail] = useState('')
  const [said, setSaid] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const { data, isError } = useQuery({
    queryKey: key,
    queryFn: () => get<StaffView>(`/plans/${planId}/staff`),
    enabled: !!planId,
  })

  const takeoverKey = ['takeover', planId]
  const { data: takeover } = useQuery({
    queryKey: takeoverKey,
    queryFn: () => get<TakeoverView>(`/plans/${planId}/staff/takeover`),
    enabled: !!planId,
  })
  const { data: account } = useAccount()

  const refreshTakeover = (next: TakeoverView) => qc.setQueryData(takeoverKey, next)
  const askTakeover = useMutation({
    mutationFn: () => post<TakeoverView>(`/plans/${planId}/staff/takeover`),
    onSuccess: refreshTakeover,
  })
  const declineTakeover = useMutation({
    mutationFn: () => post<TakeoverView>(`/plans/${planId}/staff/takeover/decline`),
    onSuccess: refreshTakeover,
  })
  const withdrawTakeover = useMutation({
    mutationFn: () => del<TakeoverView>(`/plans/${planId}/staff/takeover`),
    onSuccess: refreshTakeover,
  })

  const invite = useMutation({
    mutationFn: (to: string) => post<{ email: string; resent: boolean }>(`/plans/${planId}/staff/invites`, { email: to }),
    onSuccess: (made) => {
      setEmail('')
      setError(null)
      setSaid(made.resent ? `A new link is on its way to ${made.email}.` : `Invitation sent to ${made.email}.`)
      void qc.invalidateQueries({ queryKey: key })
    },
    onError: (e: Error) => {
      setSaid(null)
      setError(e.message)
    },
  })

  const [rowError, setRowError] = useState<string | null>(null)
  const afterRowAction = {
    onSuccess: () => {
      setRowError(null)
      void qc.invalidateQueries({ queryKey: key })
      void qc.invalidateQueries({ queryKey: ['takeover', planId] })
    },
    onError: (e: Error) => setRowError(e.message),
  }
  const removeLeader = useMutation({
    mutationFn: (id: string) => del<void>(`/plans/${planId}/staff/${id}`),
    ...afterRowAction,
  })
  const transferTo = useMutation({
    mutationFn: (id: string) => post<void>(`/plans/${planId}/staff/${id}/ownership`),
    ...afterRowAction,
  })

  const revoke = useMutation({
    mutationFn: (id: string) => del<void>(`/plans/${planId}/staff/invites/${id}`),
    onSuccess: () => void qc.invalidateQueries({ queryKey: key }),
  })

  const iAmOwner = !!data?.staff.some((m) => m.role === 'owner' && m.email === account?.email)

  if (isError) {
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
        <Note tone="error">Faction settings could not be loaded.</Note>
      </main>
    )
  }
  if (!data) return <main className="mx-auto h-64 w-full max-w-[1120px] px-4 pt-8" aria-busy="true" />

  return (
    <main data-testid="faction-settings" className="mx-auto flex w-full max-w-[1120px] flex-col gap-6 px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="text-[26px] font-bold tracking-tight">Faction settings</h1>
      <SettingsTabs planId={planId} />

      <section className="flex flex-col gap-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 className="text-[17px] font-semibold">{data.shortName}&rsquo;s leaders</h2>
        </div>

        <Card className="overflow-x-auto p-0">
          <table className="w-full min-w-[560px] border-collapse text-left">
            <thead>
              <tr className="border-b border-line text-[11.5px] uppercase tracking-wider text-muted">
                <th className="px-4 py-3 font-semibold">Person</th>
                <th className="px-4 py-3 font-semibold">Role</th>
                <th className="px-4 py-3 font-semibold">Can</th>
                <th className="px-4 py-3 font-semibold">Status</th>
                <th className="px-4 py-3"><span className="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody data-testid="staff-rows">
              {data.staff.map((m) => (
                <tr key={m.accountId} className="border-b border-line last:border-0">
                  <td className="px-4 py-3">
                    <span className="block text-[14px] font-medium">{m.displayName ?? m.email}</span>
                    <span className="block text-[12.5px] text-muted">{m.email}</span>
                  </td>
                  <td className="px-4 py-3 text-[14px]">
                    {m.role === 'owner' ? 'Faction leader (owner)' : 'Co-leader'}
                  </td>
                  <td className="px-4 py-3 text-[13.5px] text-muted">
                    {m.role === 'owner' ? 'Everything' : 'Same as the leader, except delete or transfer'}
                  </td>
                  <td className="px-4 py-3">
                    {m.emailConfirmed ? (
                      <Chip tone="green">Email confirmed</Chip>
                    ) : (
                      <Chip tone="amber">Email not confirmed</Chip>
                    )}
                  </td>
                  <td className="px-4 py-3 text-right">
                    {/* The owner has no menu: the server refuses to remove them, and handing the side
                        to yourself does nothing. Both would be buttons that only ever fail. */}
                    {m.role !== 'owner' && (
                      <LeaderMenu
                        name={m.displayName ?? m.email}
                        canTransfer={iAmOwner}
                        busy={removeLeader.isPending || transferTo.isPending}
                        onRemove={() => removeLeader.mutate(m.accountId)}
                        onTransfer={() => transferTo.mutate(m.accountId)}
                      />
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
        {rowError && <Note tone="error">{rowError}</Note>}

        <p className="m-0 text-[12.5px] text-muted">
          A role reaches Tracking only for a confirmed email.
        </p>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-[17px] font-semibold">Add a co-leader</h2>
        <form
          className="flex flex-wrap items-start gap-2"
          onSubmit={(e) => {
            e.preventDefault()
            if (email.trim()) invite.mutate(email.trim())
          }}
        >
          <Input
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="their email address"
            aria-label="Their email address"
            className="min-w-0 flex-1"
          />
          <Button type="submit" disabled={!email.trim() || invite.isPending}>
            <UserPlus size={15} aria-hidden /> Send invitation
          </Button>
        </form>
        {said && <Note tone="info">{said}</Note>}
        {error && <Note tone="error">{error}</Note>}

        {data.invites.length > 0 && (
          <ul data-testid="pending-invites" className="flex flex-col gap-2">
            {data.invites.map((i) => (
              <li key={i.id} className="flex flex-wrap items-center justify-between gap-2 rounded-[10px] bg-raised px-3 py-2">
                <span className="text-[13.5px]">
                  {i.email} · waiting for an answer
                </span>
                <Button variant="ghost" onClick={() => revoke.mutate(i.id)} disabled={revoke.isPending}>
                  Withdraw
                </Button>
              </li>
            ))}
          </ul>
        )}
      </section>

      <PermissionsMatrix shortName={data.shortName} />

      <Takeover
        view={takeover}
        iAmOwner={iAmOwner}
        onAsk={() => askTakeover.mutate()}
        onDecline={() => declineTakeover.mutate()}
        onWithdraw={() => withdrawTakeover.mutate()}
      />
    </main>
  )
}

/**
 * The "…" menu on a leader row (#1231, review M8).
 *
 * Two actions, because the plan has two staff roles. The board's "Change role" is the same thing as
 * Transfer ownership here: the only role change that exists is who the owner is. Both actions ask
 * first, because Remove takes the person's Tracking access and Transfer moves the scheduled sends.
 * Transfer shows only to the owner; the server refuses anybody else, and a button that only fails
 * is noise.
 */
function LeaderMenu({
  name, canTransfer, busy, onRemove, onTransfer,
}: {
  name: string
  canTransfer: boolean
  busy: boolean
  onRemove: () => void
  onTransfer: () => void
}) {
  const [open, setOpen] = useState(false)
  const [asking, setAsking] = useState<'remove' | 'transfer' | null>(null)
  const close = () => { setOpen(false); setAsking(null) }

  if (asking) {
    const remove = asking === 'remove'
    return (
      <div role="alertdialog" aria-label={remove ? `Remove ${name}` : `Hand the side to ${name}`}
        className="flex flex-col items-end gap-2">
        <p className="m-0 max-w-[260px] text-[12.5px] text-muted">
          {remove
            ? `Remove ${name} from this side? Their Tracking access ends.`
            : `Hand this side to ${name}? You become a co-leader and your scheduled sends move to them.`}
        </p>
        <div className="flex gap-2">
          <Button variant="ghost" onClick={close}>Cancel</Button>
          <Button disabled={busy} onClick={() => { (remove ? onRemove : onTransfer)(); close() }}>
            {remove ? 'Remove' : 'Hand over'}
          </Button>
        </div>
      </div>
    )
  }

  return (
    <div className="flex items-center justify-end gap-2">
      {open && (
        <>
          <Button variant="ghost" onClick={() => setAsking('remove')}>Remove</Button>
          {canTransfer && <Button variant="ghost" onClick={() => setAsking('transfer')}>Transfer ownership</Button>}
        </>
      )}
      <Button variant="ghost" aria-label={`Actions for ${name}`} aria-expanded={open} onClick={() => setOpen(!open)}>
        <MoreHorizontal size={16} aria-hidden />
      </Button>
    </div>
  )
}

/**
 * "What each role can do", copied from S03 cell by cell.
 *
 * It is static on purpose. This is the published description of the rules, and the rules live in
 * the per-plan policy on the server. A table generated from the client's idea of the rules would
 * drift from the server's and nobody would notice until somebody was refused.
 */
function PermissionsMatrix({ shortName }: { shortName: string }) {
  const rows: [string, string, string, string, string][] = [
    ['Recruiting, roster, change requests', '✓', '✓', 'view', 'view roster'],
    ['Units', '✓', '✓', 'view', 'view'],
    ['Briefing, map, radio, files', '✓', '✓', "read; leaders' annex", 'read'],
    ['Announcements', '✓', '✓', '—', '—'],
    ['Send to Tracking, now or scheduled', '✓', '✓ own account', '—', '—'],
    ['Send update; withdraw', '✓', '✓', '—', '—'],
    ['Emails and emergency contacts', '✓', '✓', 'own unit, email only', '—'],
    [`Head count (${shortName} total)`, '✓', '✓', '✓', '—'],
    ['Delete the plan, transfer ownership', '✓', 'after 72 h takeover', '—', '—'],
  ]

  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-[17px] font-semibold">What each role can do</h2>
      <Card className="overflow-x-auto p-0">
        <table data-testid="permissions-matrix" className="w-full min-w-[640px] border-collapse text-left">
          <thead>
            <tr className="border-b border-line text-[11.5px] uppercase tracking-wider text-muted">
              <th className="px-4 py-3 font-semibold" />
              <th className="px-4 py-3 font-semibold">Faction leader</th>
              <th className="px-4 py-3 font-semibold">Co-leader</th>
              <th className="px-4 py-3 font-semibold">Platoon / squad leader</th>
              <th className="px-4 py-3 font-semibold">Player</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(([what, leader, co, unit, player]) => (
              <tr key={what} className="border-b border-line last:border-0">
                <th scope="row" className="px-4 py-3 text-[13.5px] font-normal">{what}</th>
                {[leader, co, unit, player].map((cell, i) => (
                  <td key={i} className="px-4 py-3 text-[13.5px] text-muted">{cell}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </Card>
    </section>
  )
}

/**
 * "If the faction leader goes quiet", S03 (#1011).
 *
 * The copy stays on the page whether or not anybody has asked, because it is the rule, and a
 * leader should be able to read it before it matters rather than only once it does.
 */
function Takeover({
  view, iAmOwner, onAsk, onDecline, onWithdraw,
}: {
  view: TakeoverView | undefined
  iAmOwner: boolean
  onAsk: () => void
  onDecline: () => void
  onWithdraw: () => void
}) {
  const open = view?.isOpen ?? false

  return (
    <section data-testid="takeover" className="flex flex-col gap-3">
      <h2 className="text-[17px] font-semibold">If the faction leader goes quiet</h2>

      <Note tone={open ? 'warn' : 'info'}>
        A co-leader can ask to take over this side. The faction leader is emailed; with no answer in
        72 hours, the co-leader becomes owner and scheduled sends move to their account. In Tracking,
        co-leaders can already end the game.
      </Note>

      {open && view?.autoApproveAt && (
        <p data-testid="takeover-open" className="m-0 text-[14px]">
          <strong>{view.isMine ? 'You' : view.requestedBy}</strong>
          {view.isMine ? ' asked to take this side over.' : ' asked to take this side over.'}{' '}
          Without an answer it happens on {formatWhen(view.autoApproveAt)}.
        </p>
      )}

      <div className="flex flex-wrap gap-2">
        {!open && !iAmOwner && (
          <Button variant="ghost" onClick={onAsk}>Ask to take over</Button>
        )}
        {open && iAmOwner && (
          <Button onClick={onDecline}>No, I am still here</Button>
        )}
        {open && view?.isMine && (
          <Button variant="ghost" onClick={onWithdraw}>Withdraw my request</Button>
        )}
      </div>
    </section>
  )
}

/** "Tuesday 9 December, 18:00" — a leader has three days, so the day matters more than the minute. */
function formatWhen(iso: string) {
  const d = new Date(iso)
  return `${d.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' })}, ${d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', hour12: false })}`
}
