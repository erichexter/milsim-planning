import { Link, useNavigate, useParams } from 'react-router'
import { Lock } from 'lucide-react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useAccount } from '@/hooks/useAccount'
import { clearSession } from '@/lib/session'
import type { OverviewView, PlanRole } from '@/lib/api'

/** "a squad leader", "a platoon leader", "a player": how E03 names the reader's standing on the side. */
function roleWords(role: PlanRole): string {
  switch (role) {
    case 'platoonLeader':
      return 'a platoon leader'
    case 'squadLeader':
      return 'a squad leader'
    default:
      return 'a player'
  }
}

/**
 * E03 (#1009): a unit leader opened an edit route. The side is theirs to view, not to change, so the
 * card names who may change it, who they are signed in as, and the two things they can still do: view
 * the roster, or ask for a change. "Switch account" is for the common case of the wrong tab.
 */
export function NoAccessCard({
  shortName,
  sideName,
  ownerName,
  myRole,
}: {
  shortName: string
  sideName: string
  ownerName: string
  myRole: PlanRole
}) {
  const { planId = '' } = useParams()
  const account = useAccount()
  const navigate = useNavigate()
  const qc = useQueryClient()

  const me = account.data
  const callsign = useCallsign()
  const signedInAs = me
    ? `${me.displayName ?? me.email}${callsign ? ` (${callsign})` : ''}`
    : 'another account'

  const switchAccount = () => {
    clearSession()
    qc.clear()
    navigate('/sign-in', { replace: true })
  }

  return (
    <main className="grid min-h-[70vh] place-items-center px-4" data-testid="plan-no-access">
      <div className="w-full max-w-[520px] rounded-[12px] border border-line bg-panel p-6 md:p-7">
        <span className="grid h-12 w-12 place-items-center rounded-[10px] bg-warn-bg text-warn" aria-hidden>
          <Lock size={22} />
        </span>

        <h1 className="mt-4 text-[22px] font-bold leading-tight" data-testid="no-access-heading">
          Roster editing is for {ownerName} and his co-leaders
        </h1>

        <p className="mt-3 text-[14px] leading-relaxed text-muted">
          Recruiting and import change the side. You are signed in as {signedInAs}, {roleWords(myRole)} in{' '}
          {sideName}. You can view {shortName}'s roster; {ownerName} and his co-leaders change it.
        </p>

        <p className="mt-4 text-[14px] text-muted">Want to move yourself? Ask with a change request.</p>

        <div className="mt-5 flex flex-wrap gap-3">
          <Link
            to={`/plans/${planId}/roster`}
            className="inline-flex h-10 items-center rounded-[8px] bg-button px-5 text-[15px] font-semibold text-white no-underline hover:bg-button-hover"
          >
            View roster
          </Link>
          <Link
            to={`/plans/${planId}/roster`}
            className="inline-flex h-10 items-center rounded-[8px] border border-control px-5 text-[15px] font-semibold text-fg no-underline hover:bg-raised"
          >
            Request a change
          </Link>
        </div>

        <div className="mt-6 border-t border-line pt-4 text-[13px] text-muted">
          Wrong account?{' '}
          <button type="button" onClick={switchAccount} className="font-semibold text-link hover:underline">
            Switch account
          </button>
        </div>
      </div>
    </main>
  )
}

/* The reader's callsign rides on the overview the workspace already loaded. Read it from the cache so
 * this card needs no second request. */
function useCallsign(): string | null {
  const { planId = '' } = useParams()
  const { data } = useQuery<OverviewView>({ queryKey: ['overview', planId], enabled: false })
  return data?.myCallsign ?? null
}
