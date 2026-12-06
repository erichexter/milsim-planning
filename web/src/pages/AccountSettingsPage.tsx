import { useEffect, useState, type FormEvent } from 'react'
import { Link, NavLink } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, User } from 'lucide-react'
import { LeaveDialog } from '@/components/UnsavedChanges'
import { useDraft, useUnsavedChanges } from '@/hooks/useUnsavedChanges'
import { Button, Card, Field, Input, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, put, type Account } from '@/lib/api'
import { cn, initials, monthYear } from '@/lib/utils'
import { LoadError } from './MyPlansPage'

function SettingsNav() {
  return (
    <aside className="border-line px-4 pt-4 md:min-h-[calc(100vh-56px)] md:w-[260px] md:shrink-0 md:border-r md:px-3 md:py-8">
      <h2 className="mx-3 mb-4 mt-0 hidden text-[22px] font-bold md:block">Settings</h2>
      <nav aria-label="Settings" className="flex gap-2 md:flex-col">
        <NavLink
          to="/settings/account"
          className={({ isActive }) =>
            cn('flex items-center gap-3 rounded-[10px] px-3 py-2.5 text-[15px] no-underline', isActive ? 'border border-line bg-raised font-semibold text-fg' : 'text-muted hover:text-fg')
          }
        >
          <User size={18} aria-hidden /> Account
        </NavLink>
      </nav>
      <p className="mx-3 mt-6 hidden text-[13px] text-muted md:block">Shared with BLUFOR Tracking</p>
    </aside>
  )
}

/**
 * S01 (M0 part: name and email). One BLUFOR account for both products: the email and password belong to
 * the account in Tracking; Planning keeps the name. The name form is the X01 reference: Save turns off
 * offline, the draft stays on this device, and leaving with changes asks first.
 */
export function AccountSettingsPage() {
  const account = useAccount()
  const queryClient = useQueryClient()
  const online = useOnline()
  const a = account.data
  const [draft, saveDraft] = useDraft('account.name')
  const [name, setName] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)
  const [busy, setBusy] = useState(false)

  // Start from the device draft if one survived a closed tab, else from the account.
  useEffect(() => {
    if (a && name === null) setName(draft ?? a.displayName ?? '')
  }, [a, draft, name])

  const dirty = !!a && name !== null && name.trim() !== (a.displayName ?? '')
  const blocker = useUnsavedChanges(dirty)

  useEffect(() => {
    if (!a || name === null) return
    saveDraft(dirty ? name : null)
  }, [a, name, dirty, saveDraft])

  async function save(e: FormEvent) {
    e.preventDefault()
    if (!name) return
    setBusy(true)
    setError(null)
    setSaved(false)
    try {
      const updated = await put<Account>('account', { displayName: name })
      queryClient.setQueryData(['account', 'signed-in'], updated)
      saveDraft(null)
      setName(updated.displayName ?? '')
      setSaved(true)
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'Could not save.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="md:flex">
      <SettingsNav />
      <main className="w-full max-w-[720px] px-4 pb-16 pt-6 md:px-12 md:pt-9">
        <h1 className="m-0 text-[28px] font-bold">Account</h1>
        <p className="mb-0 mt-2 text-[15px] text-muted">One BLUFOR account for Planning and Tracking. Changes here apply to both.</p>

        {account.isError && <LoadError error={account.error} onRetry={() => account.refetch()} what="Your account did not load" />}
        {account.isPending && <div className="skeleton mt-6 h-64 w-full rounded-[12px]" aria-label="Loading your account" />}

        {a && name !== null && (
          <>
            <Card className="mt-6 p-6">
              <div className="flex items-center gap-4">
                <span className="flex h-14 w-14 items-center justify-center rounded-full bg-avatar-bg text-[20px] font-bold text-lime" aria-hidden>
                  {initials(a.displayName, a.email)}
                </span>
                <div className="min-w-0">
                  <div className="truncate text-[18px] font-semibold">{a.displayName ?? 'No name yet'}</div>
                  <div className="truncate text-[14px] text-muted">
                    {a.email} · member since {monthYear(a.createdAt)}
                  </div>
                </div>
              </div>

              <form onSubmit={save} className="mt-6 flex flex-col gap-5">
                {draft && dirty && <Note tone="info">An unsaved name from your last visit is back. Save it or change it.</Note>}
                <Field label="Name" htmlFor="name" error={error} hint="Players on your side see it. Callsigns are set per event.">
                  <Input
                    id="name"
                    value={name}
                    maxLength={100}
                    onChange={(e) => {
                      setName(e.target.value)
                      setSaved(false)
                    }}
                  />
                </Field>
                <Field
                  label="Email"
                  htmlFor="email"
                  hint={
                    a.emailConfirmed ? (
                      <span className="inline-flex items-center gap-1.5 text-ok">
                        <CheckCircle2 size={14} aria-hidden /> Confirmed for BLUFOR Planning
                      </span>
                    ) : (
                      <>
                        Not confirmed yet. <Link to="/confirm-email?next=/settings/account">Confirm it</Link> to take a place or a role on a side.
                      </>
                    )
                  }
                >
                  <Input id="email" value={a.email} readOnly />
                </Field>
                <div className="flex flex-wrap items-center gap-4">
                  <Button type="submit" disabled={!dirty || busy || !online || name.trim().length === 0}>
                    {busy ? 'Saving…' : 'Save name'}
                  </Button>
                  {!online && dirty && <span className="text-[13.5px] text-warn">Save is off until you reconnect. Your text stays on this device.</span>}
                  {saved && !dirty && <span className="text-[13.5px] text-ok">Saved.</span>}
                </div>
              </form>
            </Card>

            <Card className="mt-4 flex flex-wrap items-center justify-between gap-4 p-6">
              <div>
                <div className="text-[17px] font-semibold">Password</div>
                <div className="text-[14px] text-muted">Your BLUFOR password signs you in to Planning and Tracking.</div>
              </div>
              <Link
                to={`/reset-password?email=${encodeURIComponent(a.email)}`}
                className="inline-flex h-10 items-center rounded-[8px] border border-line bg-panel px-5 text-[15px] font-semibold text-fg no-underline hover:bg-raised"
              >
                Change password
              </Link>
            </Card>
          </>
        )}
        <LeaveDialog blocker={blocker} what="Name" />
      </main>
    </div>
  )
}
