import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { clearSession } from '@/lib/session'
import { ApiError, NetworkError, del, get, type AccountDeletionPreview, type OwnedPlanFate } from '@/lib/api'
import { LoadError } from '@/pages/MyPlansPage'

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

/** "Raven's plan for OP: KESTREL RIDGE (Planning)", or "… (draft)" for a side not yet recruiting. */
function planTitle(p: OwnedPlanFate): string {
  return `${p.side}'s plan for ${p.eventName} ${p.isDraft ? '(draft)' : '(Planning)'}`
}

/** The BLUFOR app's own web deletion page (airsoft-app DELETE_ACCOUNT_WEB, the Play "Delete account URL"). */
export const BLUFOR_DELETE_URL = 'https://hexception.com/apps/blufor/delete-account'

/**
 * S01's delete-account card (#1012). It says what happens to each side the person leads before they
 * delete the account: a side with a co-leader is handed on, a side with none is deleted. The person
 * reads the outcome first, then confirms.
 *
 * PLANNING ONLY (#1380). DELETE /account runs AccountDeletionService.EraseAsync, which never calls
 * BLUFOR Tracking: the email, password and BLUFOR app account stay, and the next sign-in makes a new,
 * empty Planning account (TrackingAuthHandler.SyncAccountAsync). Every sentence below is what EraseAsync
 * does; keep them in step with it. The BLUFOR app path is the app's own: Games screen, initials button,
 * "Delete account…" (airsoft-app Home/AccountSheet.swift, ui/home/AccountScreens.kt).
 */
export function DeleteAccountCard() {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const online = useOnline()
  const preview = useQuery({ queryKey: ['account', 'deletion'], queryFn: () => get<AccountDeletionPreview>('account/deletion') })

  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function remove() {
    setBusy(true)
    setError(null)
    try {
      await del<void>('account')
      clearSession()
      queryClient.clear()
      navigate('/', { replace: true })
    } catch (err) {
      setError(errorText(err, 'Your Planning account was not deleted.'))
      setBusy(false)
    }
  }

  const plans = preview.data?.ownedPlans ?? []

  return (
    <Card className="mt-4 border-err p-6" data-testid="delete-account">
      <h2 className="m-0 text-[17px] font-semibold text-err">Delete Planning account</h2>
      <p className="mb-0 mt-1 text-[14px] text-muted">This deletes your BLUFOR Planning account and your Planning data only.</p>
      <p className="mb-0 mt-3 text-[14px] font-semibold">Plans you lead</p>

      {preview.isError && <LoadError error={preview.error} onRetry={() => preview.refetch()} what="Your plans did not load" />}
      {preview.isPending && <div className="skeleton mt-4 h-16 w-full rounded-note" aria-label="Loading what you own" />}

      {preview.data && plans.length > 0 && (
        <>
          <ul className="m-0 mt-4 flex list-none flex-col gap-3 p-0">
            {plans.map((p) => (
              <li key={p.planId}>
                <div className="text-[15px] font-semibold">{planTitle(p)}</div>
                <div className={p.goesTo ? 'text-[14px] text-muted' : 'text-[14px] text-warn'}>
                  {p.goesTo ? `Goes to ${p.goesTo}, co-leader` : 'No co-leader: deleted'}
                </div>
              </li>
            ))}
          </ul>
          <p className="mb-0 mt-4 text-[14px] text-muted">Each plan goes to its first co-leader (the one added first). A plan with no co-leader is deleted.</p>
          <p className="mb-0 mt-2 text-[14px]">To keep a plan, add a co-leader first.</p>
        </>
      )}

      {preview.data && plans.length === 0 && (
        <p className="mb-0 mt-4 text-[14px] text-muted">You do not lead any sides. Nothing is handed on.</p>
      )}

      <p className="mb-0 mt-4 text-[14px] font-semibold">Also</p>
      <ul className="m-0 mt-2 flex list-disc flex-col gap-1.5 pl-5 text-[14px] text-muted" data-testid="delete-account-also">
        <li>If you co-lead another leader&rsquo;s plan, you stop being a co-leader there.</li>
        <li>On other leaders&rsquo; rosters, your name stays as the leader typed it. Your email and your account link are removed.</li>
        <li>A field you own goes to its first staff member. A field with no other staff is deleted, but its events stay.</li>
        <li>Your AI-assistant tokens and records are removed.</li>
        <li>Your BLUFOR email and password still sign you in. If you sign in to Planning again, you get a new, empty Planning account.</li>
      </ul>

      <Note tone="info" className="mt-4">
        <span data-testid="delete-account-blufor">
          This does not delete your BLUFOR app account. To delete it, open the BLUFOR app, tap your initials at the top of the Games screen,
          then tap Delete account. Without the app, use{' '}
          <a href={BLUFOR_DELETE_URL} target="_blank" rel="noopener noreferrer" className="text-link underline underline-offset-2">
            hexception.com/apps/blufor/delete-account
          </a>
          .
        </span>
      </Note>

      {error && (
        <Note tone="error" className="mt-4">
          {error}
        </Note>
      )}

      {asking ? (
        <div className="mt-5 flex flex-wrap items-center gap-3">
          <span className="text-[14px]">Delete your Planning account for good? This cannot be undone. Your BLUFOR app account stays.</span>
          <Button type="button" variant="danger" disabled={busy || !online} onClick={remove}>
            {busy ? 'Deleting…' : 'Yes, delete my Planning account'}
          </Button>
          <Button type="button" variant="ghost" disabled={busy} onClick={() => setAsking(false)}>
            Keep my Planning account
          </Button>
        </div>
      ) : (
        <Button type="button" variant="danger" className="mt-5" disabled={preview.isPending} onClick={() => setAsking(true)}>
          Delete Planning account…
        </Button>
      )}
    </Card>
  )
}
