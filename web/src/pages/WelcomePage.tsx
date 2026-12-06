import { useEffect, useState, type FormEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { Check } from 'lucide-react'
import { Button, Card, Field, Input, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, put, type Account } from '@/lib/api'
import { clearSession } from '@/lib/session'
import { undoNewAccount } from '@/lib/tracking'
import { safeNext } from '@/lib/utils'

/** Tracking's undo window for a new account (TR/AccountDeleteEndpoints.cs UndoWindow). */
const UNDO_WINDOW_MS = 10 * 60 * 1000

/**
 * A02: "Account made". Asks for the name players on the side will see (Tracking never sets one), then goes
 * on to confirm the email (Q18). "Not you? Undo" removes the account Tracking just made, within 10 minutes.
 */
export function WelcomePage() {
  const account = useAccount()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const online = useOnline()
  const [params] = useSearchParams()
  const next = safeNext(params.get('next'))
  const [name, setName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [confirmUndo, setConfirmUndo] = useState(false)

  const a = account.data
  useEffect(() => {
    if (a?.displayName) setName((n) => n || a.displayName!)
  }, [a?.displayName])

  async function save(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const updated = await put<Account>('account', { displayName: name })
      queryClient.setQueryData(['account', 'signed-in'], updated)
      navigate(`/confirm-email?next=${encodeURIComponent(next)}`, { replace: true })
    } catch (err) {
      setError(err instanceof ApiError ? err.message : err instanceof NetworkError ? err.message : 'Could not save the name.')
    } finally {
      setBusy(false)
    }
  }

  async function undo() {
    if (!a) return
    if (Date.now() - new Date(a.createdAt).getTime() > UNDO_WINDOW_MS) {
      setConfirmUndo(false)
      setNotice('This account was made more than 10 minutes ago, so Not you? no longer undoes it. Sign in and delete it in Settings › Account.')
      return
    }
    setBusy(true)
    try {
      await undoNewAccount()
      clearSession()
      queryClient.clear()
      navigate('/sign-in?notice=undone', { replace: true })
    } catch (err) {
      setNotice(err instanceof Error ? err.message : 'Could not undo.')
      setBusy(false)
    }
  }

  return (
    <main className="flex justify-center px-4 pb-16 pt-8 md:pt-20">
      <Card className="w-full max-w-[400px] p-6 md:p-8">
        <span className="flex h-11 w-11 items-center justify-center rounded-full bg-[#13291F] text-ok" aria-hidden>
          <Check size={22} strokeWidth={3} />
        </span>
        <h1 className="mb-1 mt-5 text-[26px] font-bold">Account made</h1>
        <p className="m-0 min-h-[22px] text-[15px]">{a ? `New account for ${a.email}.` : ''}</p>
        {!confirmUndo ? (
          <button type="button" className="mt-1 p-0 text-[15px] font-semibold text-link" onClick={() => setConfirmUndo(true)}>
            Not you? Undo (for 10 minutes)
          </button>
        ) : (
          <div className="mt-3 flex flex-col gap-2 rounded-[10px] border border-line bg-ink p-3">
            <p className="m-0 text-[14px]">Remove the account just made for {a?.email}? You can then sign in with your own email.</p>
            <div className="flex gap-2">
              <Button variant="danger" onClick={undo} disabled={busy || !online}>
                Remove it
              </Button>
              <Button variant="ghost" onClick={() => setConfirmUndo(false)}>
                Keep it
              </Button>
            </div>
          </div>
        )}
        {notice && (
          <Note tone="info" className="mt-4">
            {notice}
          </Note>
        )}

        <form onSubmit={save} className="mt-7 flex flex-col gap-4">
          <Field label="Name" htmlFor="name" error={error} hint="Players on your side see your name. Your callsign is chosen per event when you sign up.">
            <Input id="name" autoComplete="name" value={name} onChange={(e) => setName(e.target.value)} maxLength={100} required autoFocus />
          </Field>
          <Button type="submit" block className="h-12" disabled={busy || !online || name.trim().length === 0}>
            Continue
          </Button>
        </form>
        <p className="mb-0 mt-5 text-[13px] leading-relaxed text-muted">
          Joining from a faction link? You never see this page: the account is made on the join form.
        </p>
      </Card>
    </main>
  )
}
