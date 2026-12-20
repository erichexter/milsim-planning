import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { Check, Mail } from 'lucide-react'
import { CodeInput } from '@/components/CodeInput'
import { Button, Card, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, get, post, type ConfirmationState } from '@/lib/api'
import { safeNext } from '@/lib/utils'
import { eventIdParam, takeDetails } from '@/lib/signUp'
import { takeJoinDetails } from '@/lib/joinDetails'

function message(err: unknown): string {
  if (err instanceof ApiError || err instanceof NetworkError) return err.message
  return 'Something went wrong. Try again.'
}

/**
 * Planning's own email confirmation (Q18, P02b, A05 step 1). The code goes to the email on the BLUFOR
 * account; until it is confirmed the account cannot claim a place on a side or take a role.
 * A code is sent when the page opens, unless one is still live.
 */
export function ConfirmEmailPage() {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const online = useOnline()
  const [params] = useSearchParams()
  /* P02b. Arriving here from a join link means the confirmation is the last thing between this
     person and a side, so the page says what happens next, BEFORE they type the code. */
  const joinSlug = params.get('join')
  /* #1401: the side was full, so this join goes on the waitlist. The page says so, not "you are in". */
  const waitlist = params.get('waitlist') === '1'
  /* After a join, Continue opens P04 on the join page: the outcome and the app links (#1385). Before this it
     opened My plans, and the player never saw "Get BLUFOR Tracking". An explicit next still wins. */
  const next = safeNext(params.get('next'), joinSlug ? `/join/${encodeURIComponent(joinSlug)}` : undefined)
  /* K03 (#1090): arriving from a field event's sign-up page. The details the player typed wait in this tab. */
  const signUpEvent = eventIdParam(params.get('signup'))
  const [state, setState] = useState<ConfirmationState | null>(null)
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [info, setInfo] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const started = useRef(false)

  useEffect(() => {
    if (started.current) return
    started.current = true
    ;(async () => {
      try {
        const s = await get<ConfirmationState>('account/email-confirmation')
        if (!s.confirmed && !s.codeExpiresAt) setState(await post<ConfirmationState>('account/email-confirmation'))
        else setState(s)
      } catch (err) {
        setError(message(err))
      }
    })()
  }, [])

  async function resend() {
    setError(null)
    setInfo(null)
    try {
      setState(await post<ConfirmationState>('account/email-confirmation'))
      setCode('')
      setInfo('A new code is on its way. The old one no longer works.')
    } catch (err) {
      setError(message(err))
    }
  }

  async function confirm(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    setInfo(null)
    try {
      const s = await post<ConfirmationState>('account/email-confirmation/verify', { code })
      await queryClient.invalidateQueries({ queryKey: ['account'] })
      await queryClient.invalidateQueries({ queryKey: ['plans'] })

      /* The join is finished HERE, not left for the player to go back and repeat. They came
         from a link, confirmed their address, and are done: whether they are in or waiting is
         the side's decision, not another step for them. */
      if (joinSlug) {
        try {
          /* WITH WHAT THEY TYPED ON P01 (#1382). With none kept (another tab, or a reload that lost them)
             the join still goes through, so a player on the imported list is bound to their row. */
          await post(`/join/${joinSlug}`, takeJoinDetails(joinSlug) ?? {})
        } catch {
          /* Already on the side, or the link closed while they were confirming. Neither is
             something they can act on, and the plans page says which it was. */
        }
        await queryClient.invalidateQueries({ queryKey: ['plans'] })
      }

      /* The sign-up is finished HERE too, with the details they typed before the code. With none kept (another
         tab, or a reload that lost them) nothing is posted: the sign-up page opens again and asks. */
      if (signUpEvent) {
        const details = takeDetails(signUpEvent)
        if (details) {
          try {
            await post(`/sign-up/${signUpEvent}`, details)
          } catch {
            /* A callsign somebody took meanwhile, or sign-up closed. The sign-up page shows the form again,
               and its answer says which. */
          }
          await queryClient.invalidateQueries({ queryKey: ['plans'] })
        }
      }

      /* "EMAIL CONFIRMED" ONLY AFTER THE JOIN AND THE SIGN-UP ARE DONE (#1363). Its Continue button opens the
         next page, and that page reads the result once. Shown before the post answered, a fast tap opened the
         sign-up form again for a player who was in fact signed up a moment later. */
      setState(s)
    } catch (err) {
      setError(message(err))
    } finally {
      setBusy(false)
    }
  }

  if (state?.confirmed) {
    return (
      <main className="flex justify-center px-4 pb-16 pt-8 md:pt-16">
        <Card className="w-full max-w-[460px] p-6 md:p-8">
          <span className="flex h-11 w-11 items-center justify-center rounded-full bg-ok-bg text-ok" aria-hidden>
            <Check size={22} strokeWidth={3} />
          </span>
          <h1 className="mb-2 mt-5 text-[26px] font-bold">Email confirmed</h1>
          <p className="m-0 text-[15px] leading-relaxed text-muted">
            {state.email} is yours. You can now take your place on a side, or a role a faction leader gives you.
          </p>
          <Button className="mt-6 h-12" block onClick={() => navigate(next, { replace: true })}>
            Continue
          </Button>
        </Card>
      </main>
    )
  }

  return (
    <main className="flex justify-center px-4 pb-16 pt-8 md:pt-16">
      <Card className="w-full max-w-[460px] p-6 md:p-8">
        <span className="flex h-12 w-12 items-center justify-center rounded-card bg-info-bg text-link" aria-hidden>
          <Mail size={22} />
        </span>
        <h1 className="mb-2 mt-5 text-[26px] font-bold">Check your email</h1>
        <p className="m-0 text-[15px] leading-relaxed text-muted">
          We sent a 6-digit code to <span className="text-fg">{state?.email ?? 'your email'}</span>. It proves the address is yours, so nobody else can take your place on a side.
        </p>

        <form onSubmit={confirm} className="mt-6 flex flex-col gap-3">
          {error && <Note tone="error">{error}</Note>}
          {info && <Note tone="info">{info}</Note>}
          <CodeInput value={code} onChange={setCode} invalid={!!error} disabled={busy} />
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-[13.5px]">
            <span className="text-muted">Code works for 15 minutes.</span>
            <button type="button" onClick={resend} disabled={!online} className="p-0 font-semibold text-link disabled:text-muted">
              Send a new code
            </button>
          </div>
          <Button type="submit" block className="mt-2 h-12" disabled={busy || !online || code.length !== 6}>
            {busy ? 'Checking…' : 'Confirm'}
          </Button>
        </form>

        {joinSlug && (
          /* P02b's "Then" block. A player who has just typed their name into a stranger's
             link deserves to know which of two things is about to happen, BEFORE it does.
             Being told "waiting for approval" afterwards reads as a rejection. */
          <section className="mt-6" data-testid="join-outcomes">
            <h2 className="text-[15px] font-semibold text-fg">Then</h2>
            {waitlist ? (
            <div className="mt-2 rounded-control border border-line bg-raised p-4" data-testid="waitlist-outcome">
              <p className="text-sm font-semibold text-warn">The side is full: you go on the waitlist</p>
              <p className="mt-1 text-[13px] text-muted">
                You are not on the side yet. We email you if a place opens. Your event ticket is not affected.
              </p>
            </div>
            ) : (
            <div className="mt-2 flex flex-col gap-3">
              <div className="rounded-control border border-line bg-raised p-4">
                <p className="text-sm font-semibold text-ok">On the list: you are in</p>
                <p className="mt-1 text-[13px] text-muted">
                  Your email was on the side's imported roster. Your page opens with the briefing
                  and the map.
                </p>
              </div>
              <div className="rounded-control border border-line bg-raised p-4">
                <p className="text-sm font-semibold text-warn">Not on the list: waiting for approval</p>
                <p className="mt-1 text-[13px] text-muted">
                  A leader or a co-leader approves link joins. Until then you see only the side's
                  name and the event date, not the OPORD, the map or the nets.
                </p>
              </div>
            </div>
            )}
          </section>
        )}

        <p className="mb-0 mt-5 text-[13px] text-muted">
          Wrong address? It belongs to your BLUFOR account. <Link to="/settings/account">See your account</Link>.
        </p>
      </Card>
    </main>
  )
}
