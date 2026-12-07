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

/**
 * S01's delete-account card (#1012). It says what happens to each side the person leads before they
 * delete the account: a side with a co-leader is handed on, a side with none is deleted. The person
 * reads the outcome first, then confirms.
 *
 * Only the Planning half is shown. The email and password live in BLUFOR Tracking, which deletes its
 * own account and its own faction rows; Planning cannot read them.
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
      setError(errorText(err, 'Your account was not deleted.'))
      setBusy(false)
    }
  }

  const plans = preview.data?.ownedPlans ?? []

  return (
    <Card className="mt-4 border-err p-6" data-testid="delete-account">
      <h2 className="m-0 text-[17px] font-semibold text-err">Delete account</h2>
      <p className="mb-0 mt-1 text-[14px] text-muted">Deletes your account in Planning and Tracking. What happens to what you own:</p>

      {preview.isError && <LoadError error={preview.error} onRetry={() => preview.refetch()} what="Your plans did not load" />}
      {preview.isPending && <div className="skeleton mt-4 h-16 w-full rounded-[10px]" aria-label="Loading what you own" />}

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
          <p className="mb-0 mt-4 text-[14px]">To keep a plan, add a co-leader first.</p>
        </>
      )}

      {preview.data && plans.length === 0 && (
        <p className="mb-0 mt-4 text-[14px] text-muted">You do not lead any sides. Nothing is handed on.</p>
      )}

      {error && (
        <Note tone="error" className="mt-4">
          {error}
        </Note>
      )}

      {asking ? (
        <div className="mt-5 flex flex-wrap items-center gap-3">
          <span className="text-[14px]">Delete your account for good? This cannot be undone.</span>
          <Button type="button" variant="danger" disabled={busy || !online} onClick={remove}>
            {busy ? 'Deleting…' : 'Yes, delete my account'}
          </Button>
          <Button type="button" variant="ghost" disabled={busy} onClick={() => setAsking(false)}>
            Keep my account
          </Button>
        </div>
      ) : (
        <Button type="button" variant="danger" className="mt-5" disabled={preview.isPending} onClick={() => setAsking(true)}>
          Delete account…
        </Button>
      )}
    </Card>
  )
}
