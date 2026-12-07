import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation } from '@tanstack/react-query'
import { Button, Card, MarkTile, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { useSession } from '@/hooks/useSession'
import { ApiError, post } from '@/lib/api'

interface ClaimOutcome {
  factionPlanId: string
  alreadyOnPlan: boolean
  needsApproval: boolean
}

/**
 * A personal claim link: "Take your place" (#1228, review M3; board C03b).
 *
 * The leader messages this link to one person. Opening it and pressing the button puts the signed-in,
 * confirmed account on that place, and the person is on the side at once. The page shows nothing about
 * the side before that: the token is the only thing the server checks, so a wrong or used link reads
 * the same as every other dead link.
 */
export function ClaimPage() {
  const { token = '' } = useParams()
  const session = useSession()
  const { data: account } = useAccount()
  const [error, setError] = useState<{ reason: string; message: string } | null>(null)

  const claim = useMutation({
    mutationFn: () => post<ClaimOutcome>(`/claims/${encodeURIComponent(token)}`),
    onError: (e) =>
      setError(
        e instanceof ApiError
          ? { reason: e.reason, message: e.message }
          : { reason: '', message: 'That did not work. Try again.' },
      ),
  })

  const next = `/claim/${token}`
  const signedIn = !!session && !!account

  return (
    <main className="mx-auto w-full max-w-[620px] px-4 pb-16 pt-10 md:px-6">
      <Card data-testid="claim-page" className="flex flex-col gap-5 p-6 md:p-8">
        <MarkTile />

        {claim.data ? (
          <div className="flex flex-col gap-3" data-testid="claim-done">
            <h1 className="m-0 text-[24px] font-bold leading-tight tracking-tight">
              {claim.data.alreadyOnPlan ? 'You are on this side already' : 'Your place is yours'}
            </h1>
            <p className="m-0 text-[14.5px] text-muted">
              {claim.data.alreadyOnPlan
                ? 'This link was meant for you, and you are already on the list. It is closed now.'
                : 'You are on the side. Your leader sees your name with the email you signed in with.'}
            </p>
            <Link to={`/plans/${claim.data.factionPlanId}`} className="font-semibold">
              Open the side
            </Link>
          </div>
        ) : (
          <>
            <div>
              <h1 className="m-0 text-[24px] font-bold leading-tight tracking-tight">Take your place</h1>
              <p className="mt-2 mb-0 text-[14px] text-muted">
                Your leader sent you this link. It puts your account on the roster under the name
                they wrote.
              </p>
            </div>

            {!signedIn ? (
              <Note tone="info">
                Sign in first. Use the email you want your leader to see.{' '}
                <Link to={`/sign-in?next=${encodeURIComponent(next)}`} className="font-semibold">
                  Sign in or make an account
                </Link>
              </Note>
            ) : (
              <p className="m-0 text-[14px]">
                Signed in as {account.displayName ? `${account.displayName} (${account.email})` : account.email}.{' '}
                <Link to={`/sign-in?next=${encodeURIComponent(next)}`} className="font-semibold">
                  Not you? Switch account
                </Link>
              </p>
            )}

            {signedIn && !account.emailConfirmed && (
              <Note tone="info">
                <strong>Confirm your email first.</strong> A place on a roster needs a confirmed email.{' '}
                <Link to="/confirm-email" className="font-semibold">Confirm {account.email}</Link>
              </Note>
            )}

            {error && (
              <Note tone="error">
                {error.reason === 'claimUnavailable'
                  ? 'That link does not work any more. Ask your leader for a new one.'
                  : error.message}
              </Note>
            )}

            <div>
              <Button
                onClick={() => { setError(null); claim.mutate() }}
                disabled={!signedIn || !account.emailConfirmed || claim.isPending}
              >
                Take my place
              </Button>
            </div>
          </>
        )}
      </Card>
    </main>
  )
}
