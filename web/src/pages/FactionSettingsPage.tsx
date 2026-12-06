import { useState } from 'react'
import { useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { UserPlus } from 'lucide-react'
import { Button, Card, Chip, Input, Note } from '@/components/ui'
import { del, get, post, type StaffView } from '@/lib/api'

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

  const revoke = useMutation({
    mutationFn: (id: string) => del<void>(`/plans/${planId}/staff/invites/${id}`),
    onSuccess: () => void qc.invalidateQueries({ queryKey: key }),
  })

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
                </tr>
              ))}
            </tbody>
          </table>
        </Card>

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

      <Note tone="info">
        A co-leader can ask to take over this side. The faction leader is emailed; with no answer in
        72 hours, the co-leader becomes owner and scheduled sends move to their account. In Tracking,
        co-leaders can already end the game.
      </Note>
    </main>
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
