import { useState, type FormEvent } from 'react'
import { Link, Navigate, useNavigate, useSearchParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { SignedOutShell } from '@/components/AppShell'
import { Button, Card, Field, Input, MarkTile, Note, PasswordInput } from '@/components/ui'
import { noticeFor, PAGE_NOTICES, type Notice, MIN_PASSWORD_LENGTH, passwordTooShort } from '@/lib/signInNotices'
import { lastEmail } from '@/lib/session'
import { useSession } from '@/hooks/useSession'
import { enter } from '@/lib/tracking'
import { safeNext } from '@/lib/utils'

/** A notice left by the page that sent us here (sign-out), read once. */
function takeStoredNotice(): string {
  try {
    const n = sessionStorage.getItem('blufor_notice') ?? ''
    sessionStorage.removeItem('blufor_notice')
    return n
  } catch {
    return ''
  }
}

/** A01 (desktop) and A03 (phone): one form that signs in or creates the account (Tracking POST /auth/enter). */
export function SignInPage() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [email, setEmail] = useState(() => params.get('email') ?? lastEmail())
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<Notice | null>(() => PAGE_NOTICES[params.get('notice') ?? takeStoredNotice()] ?? null)
  const next = safeNext(params.get('next'))
  const session = useSession()

  async function submit(e: FormEvent) {
    e.preventDefault()

    /* The same rule Tracking enforces, checked before asking. Creating an account with a short
     * password is refused server-side either way; saying so immediately saves a round trip, and on
     * the loaded network these people are on, that round trip is the difference between a form that
     * feels broken and one that answers.
     *
     * Safe on the sign-in path too, because no account can exist with fewer than ten characters:
     * the same rule made it. */
    if (password.length < MIN_PASSWORD_LENGTH) {
      setNotice(passwordTooShort)
      return
    }

    setBusy(true)
    setNotice(null)
    try {
      const { created } = await enter(email.trim(), password)
      queryClient.clear()
      // busy stays on: this page is leaving, and the "already signed in" redirect must not race it.
      navigate(created ? `/welcome?next=${encodeURIComponent(next)}` : next, { replace: true })
    } catch (err) {
      setNotice(noticeFor(err, email.trim()))
      setBusy(false)
    }
  }

  // Already signed in (here or in Tracking web): go straight on.
  if (session && !busy) return <Navigate to={next} replace />

  return (
    <SignedOutShell>
      <main className="flex flex-col items-center px-4 pb-16 pt-8 md:pt-20">
        <Card className="w-full max-w-[400px] border-transparent bg-transparent md:border-line md:bg-panel md:p-8">
          <MarkTile size={44} />
          <h1 className="mb-2 mt-5 text-[26px] font-bold leading-tight">Sign in to BLUFOR</h1>
          <p className="m-0 text-[15px] leading-relaxed text-muted">
            One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.
          </p>

          <form onSubmit={submit} className="mt-6 flex flex-col gap-4" noValidate>
            {notice && (
              <div className="flex flex-col gap-3">
                <Note tone={notice.tone}>{notice.text}</Note>
                {notice.sub && <p className="m-0 text-[13.5px] text-muted">{notice.sub}</p>}
              </div>
            )}
            <Field label="Email" htmlFor="email">
              <Input
                id="email"
                type="email"
                autoComplete="email"
                inputMode="email"
                placeholder="you@example.com"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
              />
            </Field>
            <div className="flex flex-col gap-2">
              <Field label="Password" htmlFor="password">
                <PasswordInput
                  id="password"
                  autoComplete="current-password"
                  placeholder="10 characters or more"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
              </Field>
              <Link to={`/reset-password${email ? `?email=${encodeURIComponent(email.trim())}` : ''}`} className="self-start text-[14px] font-semibold no-underline">
                Forgot password?
              </Link>
            </div>
            {notice?.action === 'reset' && (
              <Button type="button" variant="ghost" className="self-start" onClick={() => navigate(`/reset-password?email=${encodeURIComponent(email.trim())}`)}>
                Reset password
              </Button>
            )}
            <Button type="submit" block disabled={busy} className="mt-1 h-12">
              {busy ? 'Signing in…' : 'Continue'}
            </Button>
          </form>

          <p className="mb-0 mt-5 text-[13px] leading-relaxed text-muted">
            New email? We make your account, then send a 6-digit code. You confirm it before you can join a side or take a role.
          </p>
          <hr className="my-4 border-line" />
          <p className="m-0 text-[13px] text-muted">By continuing you accept the Terms and Privacy.</p>
        </Card>
        <p className="mt-8 hidden max-w-[400px] text-center text-[13.5px] leading-relaxed text-muted md:block">
          Signing in on blufor.hexception.com/plan also signs you in to the Tracking web app (same account, same session).
        </p>
      </main>
    </SignedOutShell>
  )
}
