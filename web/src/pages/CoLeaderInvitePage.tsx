import { useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Check } from 'lucide-react'
import { Button, Card, MarkTile, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { ApiError, get, post, type InvitePageView } from '@/lib/api'
import { formatDates } from '@/lib/utils'

/**
 * A05: "BARON asks you to co-lead Task Force Raven".
 *
 * Open to whoever holds the link, signed in or not. It carries who is asking, which side, and what
 * a co-leader can do, and nothing of the plan itself: the person reading has not accepted and may
 * decline.
 */
export function CoLeaderInvitePage() {
  const { token = '' } = useParams()
  const navigate = useNavigate()
  const { data: account } = useAccount()
  const [error, setError] = useState<string | null>(null)

  const { data, isError } = useQuery({
    queryKey: ['staff-invite', token],
    queryFn: () => get<InvitePageView>(`/staff-invites/${token}`),
    enabled: !!token,
  })

  const answer = useMutation({
    mutationFn: (what: 'accept' | 'decline') => post<{ planId: string }>(`/staff-invites/${token}/${what}`),
    onSuccess: () => navigate('/plans'),
    onError: (e) => setError(e instanceof ApiError ? e.message : 'That did not work. Try again.'),
  })

  if (isError) {
    return (
      <main className="mx-auto w-full max-w-[620px] px-4 pb-16 pt-10 md:px-6">
        <Card className="flex flex-col gap-3 p-6">
          <h1 className="text-[20px] font-bold">This invitation link does not work any more</h1>
          <p className="m-0 text-[14.5px] text-muted">
            It may have been answered, withdrawn, or it ran out. Ask the faction leader to send it again.
          </p>
        </Card>
      </main>
    )
  }

  if (!data) return <main className="mx-auto h-64 w-full max-w-[620px] px-4 pt-10" aria-busy="true" />

  /* THE ADDRESS MUST MATCH, and the page says so before the buttons rather than after a refusal.
   * The board puts "Not you? Switch account" here for the same reason. */
  const signedInAs = account?.email ?? null
  const wrongAccount = signedInAs !== null && signedInAs.toLowerCase() !== data.email.toLowerCase()
  const confirmed = account?.emailConfirmed ?? false

  return (
    <main className="mx-auto w-full max-w-[620px] px-4 pb-16 pt-10 md:px-6">
      <Card className="flex flex-col gap-5 p-6 md:p-8">
        <MarkTile />

        <div>
          <h1 data-testid="invite-heading" className="text-[26px] font-bold leading-tight tracking-tight">
            {data.invitedBy} asks you to co-lead {data.sideName}
          </h1>
          <p className="mt-2 text-[14px] text-muted">
            {data.eventName} · {formatDates(data.startsOn, data.endsOn)}
            {data.fieldName ? ` · ${data.fieldName}` : ''}
          </p>
        </div>

        <section className="rounded-[12px] bg-raised p-4">
          <h2 className="m-0 text-[14.5px] font-semibold">As a co-leader you can</h2>
          <ul className="mt-3 flex flex-col gap-2">
            {[
              `Manage ${data.shortName}'s recruiting, roster and units`,
              `Write ${data.shortName}'s briefing, map and radio nets`,
              `Send ${data.shortName} to Tracking, with your own account`,
              `Take over ${data.shortName} if ${data.invitedBy} is silent for 72 hours`,
            ].map((line) => (
              <li key={line} className="flex items-start gap-2 text-[14px]">
                <Check size={16} className="mt-0.5 shrink-0 text-ok" aria-hidden />
                <span>{line}</span>
              </li>
            ))}
          </ul>
        </section>

        <p className="m-0 text-[13px] text-muted">
          Only {data.shortName}'s plan. Nobody outside {data.shortName}'s co-leaders can open it.
        </p>

        {signedInAs === null ? (
          <Note tone="info">
            Sign in as {data.email} to answer this invitation.
          </Note>
        ) : (
          <p className="m-0 text-[14px]">
            {/* The name AND the address when there is a name, the address alone when there is not.
              * A new account has no display name, and "Signed in as a@b.com (a@b.com)" is the kind
              * of thing that reads as a bug to the person it is about. */}
            Signed in as {account?.displayName ? `${account.displayName} (${signedInAs})` : signedInAs}.{' '}
            <a href="/plan/sign-in" className="font-semibold">
              Not you? Switch account
            </a>
          </p>
        )}

        {wrongAccount && (
          <Note tone="warn">
            This invitation was sent to {data.email}. Sign in as that person to accept it.
          </Note>
        )}

        {signedInAs !== null && !wrongAccount && !confirmed && (
          <Note tone="info">
            <strong>Confirm your email first.</strong> A co-leader role reaches BLUFOR Tracking only
            for a confirmed email. <a href="/plan/confirm-email" className="font-semibold">Confirm {data.email}</a>
          </Note>
        )}

        {error && <Note tone="error">{error}</Note>}

        <div className="flex flex-wrap gap-2">
          <Button
            onClick={() => answer.mutate('accept')}
            disabled={signedInAs === null || wrongAccount || !confirmed || answer.isPending}
          >
            Confirm and accept
          </Button>
          <Button
            variant="ghost"
            onClick={() => answer.mutate('decline')}
            disabled={signedInAs === null || wrongAccount || answer.isPending}
          >
            Decline
          </Button>
        </div>

        <p className="m-0 text-[12.5px] text-muted">
          Invite from {data.invitedBy} · expires {expiresIn(data.expiresAt)} · {data.invitedBy} sees your answer.
        </p>
      </Card>
    </main>
  )
}

/** "in 14 days", as the board writes it. */
function expiresIn(iso: string) {
  const days = Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000)
  if (days <= 0) return 'today'
  return `in ${days} ${days === 1 ? 'day' : 'days'}`
}
