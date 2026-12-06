import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { SignedOutShell } from '@/components/AppShell'
import { Button, Card, Field, Input, MarkTile, Note, PasswordInput } from '@/components/ui'
import { ApiError, NetworkError } from '@/lib/api'
import { clearSession } from '@/lib/session'
import { confirmPasswordReset, requestPasswordReset } from '@/lib/tracking'

/**
 * Reset password (A01 "Forgot password?", A04 "Reset password"). Tracking emails a code to the address on
 * the account and sets the new password; this page only carries the form. Tracking answers the request
 * the same for every address, so it is not an "is this email registered" test.
 */
export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const [email, setEmail] = useState(params.get('email') ?? '')
  const [step, setStep] = useState<'request' | 'confirm'>('request')
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const fail = (err: unknown) =>
    setError(
      err instanceof NetworkError
        ? err.message
        : err instanceof ApiError
          ? err.reason === 'rateLimited'
            ? 'Too many reset requests from this network. Wait a few minutes.'
            : err.message
          : 'Something went wrong. Try again.',
    )

  async function request(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await requestPasswordReset(email.trim())
      setStep('confirm')
    } catch (err) {
      fail(err)
    } finally {
      setBusy(false)
    }
  }

  async function confirm(e: FormEvent) {
    e.preventDefault()
    if (password.length < 10) {
      setError('Choose a longer password (at least 10 characters).')
      return
    }
    setBusy(true)
    setError(null)
    try {
      await confirmPasswordReset(email.trim(), code.trim(), password)
      clearSession(true)
      navigate(`/sign-in?notice=reset&email=${encodeURIComponent(email.trim())}`, { replace: true })
    } catch (err) {
      fail(err)
    } finally {
      setBusy(false)
    }
  }

  return (
    <SignedOutShell>
      <main className="flex justify-center px-4 pb-16 pt-8 md:pt-20">
        <Card className="w-full max-w-[400px] border-transparent bg-transparent md:border-line md:bg-panel md:p-8">
          <MarkTile size={44} />
          <h1 className="mb-2 mt-5 text-[26px] font-bold">Reset your password</h1>
          {step === 'request' ? (
            <form onSubmit={request} className="mt-4 flex flex-col gap-4">
              <p className="m-0 text-[15px] leading-relaxed text-muted">We email a code to the address on your BLUFOR account. The new password works in Planning and Tracking.</p>
              {error && <Note tone="error">{error}</Note>}
              <Field label="Email" htmlFor="email">
                <Input id="email" type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
              </Field>
              <Button type="submit" block className="h-12" disabled={busy || !email.trim()}>
                Send the code
              </Button>
            </form>
          ) : (
            <form onSubmit={confirm} className="mt-4 flex flex-col gap-4">
              <Note tone="info">If {email.trim()} has a BLUFOR account, a code is on its way.</Note>
              {error && <Note tone="error">{error}</Note>}
              <Field label="Code from the email" htmlFor="code">
                <Input id="code" inputMode="numeric" autoComplete="one-time-code" mono value={code} onChange={(e) => setCode(e.target.value)} required />
              </Field>
              <Field label="New password" htmlFor="new-password" hint="10 characters or more.">
                <PasswordInput id="new-password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
              </Field>
              <Button type="submit" block className="h-12" disabled={busy || !code.trim() || !password}>
                Set the new password
              </Button>
            </form>
          )}
          <p className="mb-0 mt-5 text-[14px]">
            <Link to="/sign-in">Back to sign in</Link>
          </p>
        </Card>
      </main>
    </SignedOutShell>
  )
}
