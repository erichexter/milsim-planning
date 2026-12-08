import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { Check, ExternalLink } from 'lucide-react'
import { ApiError, NetworkError, get, post, publicGet } from '@/lib/api'
import { enter } from '@/lib/tracking'
import { BluforMark, Button, Card, Field, Input, Note, PasswordInput } from '@/components/ui'
import {
  heroLine, isFull, keepDetails, openLine, placesLines, signUpBody, signUpPath,
  type MySignUp, type SignUpDetails, type SignUpDone, type SignUpPageView,
} from '@/lib/signUp'
import { waiverLabel } from '@/lib/fieldEvents'

/** The password rule is Tracking's, and the form says it before it is broken (review 2, M16). */
const MIN_PASSWORD = 10

/**
 * The sign-up page, K03 (#1090, path B). One public page for the whole event.
 *
 * NO SIDE PICKER. The field assigns sides; a player only names who they play with. The side field is drawn, as on
 * the board, so the player sees that the choice is not theirs, and it cannot be changed.
 *
 * THE WAIVER IS A LINK ONLY (README Q22). There is no tick box: the field signs players in at its own gate, and
 * BLUFOR records nothing about a waiver.
 */
export function SignUpPage() {
  const { eventId = '' } = useParams()
  const [view, setView] = useState<SignUpPageView | null>(null)
  const [mine, setMine] = useState<MySignUp | null>(null)
  const [missing, setMissing] = useState(false)

  useEffect(() => {
    publicGet<SignUpPageView>(`/sign-up/${eventId}`).then(setView).catch(() => { setMissing(true) })
    /* ONLY FOR SOMEBODY SIGNED IN AND CONFIRMED. Most people who open this have no account, so a failure here
       is the normal case and changes nothing they see. */
    get<MySignUp>(`/sign-up/${eventId}/me`).then(setMine).catch(() => { setMine(null) })
  }, [eventId])

  if (missing) {
    return (
      <main className="mx-auto max-w-xl px-4 py-16 text-center">
        <h1 className="text-xl font-semibold text-fg">That sign-up page does not exist</h1>
        <p className="mt-2 text-sm text-muted">Ask the field for the link. Sign-up may not be open yet.</p>
      </main>
    )
  }
  if (!view) return <main className="px-4 py-16 text-center text-sm text-muted">Loading…</main>

  const done = mine?.status === 'signedUp'

  return (
    <main data-testid="sign-up-page">
      {/* A PUBLIC PAGE NEEDS THE MARK ON IT. An unbranded page that asks for an email and a password is the
          shape of a phishing page. */}
      <div className="flex items-center justify-between gap-2.5 border-b border-line px-4 py-3 sm:px-8">
        <span className="flex items-center gap-2.5">
          <BluforMark size={24} />
          <span className="text-[17px] font-bold tracking-tight text-fg">BLUFOR</span>
        </span>
        {!mine && <Link to={`/sign-in?next=${encodeURIComponent(signUpPath(eventId))}`} className="text-[15px] font-semibold text-fg no-underline">Sign in</Link>}
      </div>

      <header className="border-b border-line bg-raised px-4 pb-24 pt-10 sm:px-8 sm:pt-14 lg:pb-28">
        <div className="mx-auto max-w-[1120px]">
          {view.fieldName && <p className="m-0 text-[15px] font-semibold text-ok">{view.fieldName} presents</p>}
          <h1 className="m-0 mt-2 text-[34px] font-bold leading-tight break-words text-fg sm:text-[44px]">{view.name}</h1>
          <p className="m-0 mt-2 text-[15px] text-fg/90 sm:text-[17px]">{heroLine(view)}</p>
          <p data-testid="open-chip"
            className={`mt-5 inline-flex items-center gap-1.5 rounded-full px-3 py-1 text-[12px] font-bold uppercase tracking-wide ${view.isOpen ? 'bg-ok-bg text-ok' : 'bg-warn-bg text-warn'}`}>
            <span aria-hidden>●</span> {openLine(view)}
          </p>
        </div>
      </header>

      <div className="px-4 pb-16 sm:px-8">
      <div className="mx-auto grid max-w-[1120px] grid-cols-1 gap-8 lg:grid-cols-[1fr_460px]">
        <div className="order-2 flex flex-col gap-9 pt-2 lg:order-1 lg:pt-10">
          <section data-testid="places">
            <h2 className="m-0 text-[21px] font-bold text-fg">Places (sides set by the field)</h2>
            <div className="mt-3 grid gap-4 sm:grid-cols-2">
              {view.sides.map((s) => {
                const p = placesLines(s)
                return (
                  <Card key={s.name} className="overflow-hidden p-0">
                    <div className="h-1" style={{ background: s.color ?? 'currentColor' }} aria-hidden />
                    <div className="p-4">
                      <div className="text-[17px] font-bold text-fg">{s.name}</div>
                      <div className="text-[14px] text-muted">{p.taken}</div>
                      {s.cap != null && (
                        <div className="mt-3 h-1.5 overflow-hidden rounded-full bg-line">
                          <div className="h-full rounded-full" style={{ width: `${p.percent}%`, background: s.color ?? 'currentColor' }} />
                        </div>
                      )}
                      {p.left && <div className="mt-2 text-[14px] font-semibold text-fg">{p.left}</div>}
                    </div>
                  </Card>
                )
              })}
            </div>
          </section>

          <section data-testid="what-you-need">
            <h2 className="m-0 text-[21px] font-bold text-fg">What you need</h2>
            <ul className="m-0 mt-3 flex list-none flex-col gap-2.5 p-0 text-[15px] text-fg">
              {[view.eyeProtection, view.fpsLimits, 'Optional: BLUFOR Tracking on your phone for the live map']
                .filter((x): x is string => !!x)
                .map((x) => <Need key={x}>{x}</Need>)}
              {view.waiverUrl && <Need>{`The field's waiver: read it at ${waiverLabel(view.waiverUrl)}; you sign it at the gate`}</Need>}
            </ul>
          </section>

          {(view.fieldName || view.organizer) && (
            <section>
              <h2 className="m-0 text-[21px] font-bold text-fg">Organizer</h2>
              <p className="m-0 mt-2 text-[15px] text-fg">{[view.fieldName, view.organizer].filter(Boolean).join(' · ')}</p>
            </section>
          )}
        </div>

        <Card className="order-1 -mt-16 self-start p-6 lg:order-2 lg:-mt-12" data-testid="sign-up-form">
          {done ? (
            <Done planId={mine.planId} callsign={mine.callsign} />
          ) : !view.isOpen ? (
            <>
              <h2 className="m-0 text-[24px] font-bold">Sign-up is closed</h2>
              <p className="mb-0 mt-2 text-[15px] text-muted">Ask the organizer whether the field takes walk-ups at the gate.</p>
            </>
          ) : isFull(view.sides) ? (
            <>
              <h2 className="m-0 text-[24px] font-bold">Every place is taken</h2>
              <p className="mb-0 mt-2 text-[15px] text-muted">Ask the organizer whether the field takes walk-ups at the gate.</p>
            </>
          ) : (
            <SignUpForm view={view} onDone={(m) => { setMine(m) }} />
          )}
        </Card>
      </div>
      </div>
    </main>
  )
}

function Need({ children }: { children: string }) {
  return (
    <li className="flex items-start gap-3">
      <Check size={18} className="mt-0.5 shrink-0 text-ok" aria-hidden /> {children}
    </li>
  )
}

function Done({ planId, callsign }: { planId: string | null; callsign: string | null }) {
  return (
    <div data-testid="signed-up">
      <span className="flex h-11 w-11 items-center justify-center rounded-full bg-ok-bg text-ok" aria-hidden>
        <Check size={22} strokeWidth={3} />
      </span>
      <h2 className="mb-0 mt-4 text-[24px] font-bold">You are signed up{callsign ? `, ${callsign}` : ''}</h2>
      <p className="mb-0 mt-2 text-[15px] text-muted">
        The field puts you on a side and in a squad before game day. Friends you named play with you.
      </p>
      {planId && (
        <Link to={`/plans/${planId}/home`} className="mt-4 inline-block font-semibold text-link no-underline hover:underline">
          Open your page
        </Link>
      )}
    </div>
  )
}

function SignUpForm({ view, onDone }: { view: SignUpPageView; onDone: (m: MySignUp) => void }) {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [d, setD] = useState<SignUpDetails>({ name: '', callsign: '', team: '', playWith: '', emergencyContact: '' })
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const asks = (k: string) => view.questions.includes(k)
  const set = (k: keyof SignUpDetails) => (e: React.ChangeEvent<HTMLInputElement>) => { setD((x) => ({ ...x, [k]: e.target.value })) }

  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    setBusy(true)
    const body = signUpBody(d, view.questions)
    try {
      /* ONE STEP for the account: "Have an account? Same form, we sign you in." Tracking decides whether this
         makes an account or signs in. */
      await enter(email.trim(), password)
      try {
        const res = await post<SignUpDone>(`/sign-up/${view.eventId}`, body)
        onDone({ status: 'signedUp', planId: res.planId, callsign: body.callsign ?? null })
      } catch (err) {
        if (err instanceof ApiError && err.reason === 'emailNotConfirmed') {
          /* The usual case for a new account. The details wait in this tab, and the code page signs them up. */
          keepDetails(view.eventId, body)
          navigate(`/confirm-email?signup=${view.eventId}&next=${encodeURIComponent(signUpPath(view.eventId))}`)
          return
        }
        throw err
      }
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'That did not work. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form onSubmit={(e) => void submit(e)} data-testid="sign-up-fields">
      <h2 className="m-0 text-[24px] font-bold">Sign up</h2>
      <fieldset className="m-0 mt-2 flex min-w-0 flex-col gap-3 border-0 p-0" disabled={busy}>
        <legend className="text-[15px] font-semibold text-fg/90">1&nbsp; Your BLUFOR account</legend>
        <p className="m-0 text-[13.5px] text-muted">
          One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.
        </p>
        <Field label="Email" htmlFor="su-email">
          <Input id="su-email" type="email" required autoComplete="email" value={email} placeholder="you@example.com"
            onChange={(e) => { setEmail(e.target.value) }} />
        </Field>
        <Field label="Password" htmlFor="su-password">
          <PasswordInput id="su-password" required minLength={MIN_PASSWORD} autoComplete="current-password" value={password}
            placeholder={`${MIN_PASSWORD} characters or more`} onChange={(e) => { setPassword(e.target.value) }} />
        </Field>
        <p className="m-0 text-[13.5px] text-muted">
          Have an account? Same form, we sign you in. <Link to="/reset-password" className="font-semibold text-link no-underline">Forgot password?</Link>
        </p>
      </fieldset>

      <hr className="my-5 border-line" />

      <fieldset className="m-0 flex min-w-0 flex-col gap-3 border-0 p-0" disabled={busy}>
        <legend className="text-[15px] font-semibold text-fg/90">2&nbsp; Event details</legend>
        <Field label="Side" htmlFor="su-side">
          <select id="su-side" disabled className="h-10 rounded-control border border-line bg-ink px-3 text-[15px] text-fg">
            <option>The field assigns sides</option>
          </select>
        </Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Name" htmlFor="su-name" required>
            <Input id="su-name" required maxLength={100} autoComplete="name" value={d.name} placeholder="Dana Ruiz" onChange={set('name')} />
          </Field>
          {asks('callsign') && (
            <Field label="Callsign" htmlFor="su-callsign" required>
              <Input id="su-callsign" mono required maxLength={50} value={d.callsign} placeholder="VIPER" onChange={set('callsign')} />
            </Field>
          )}
          {asks('team') && (
            <Field label="Team" htmlFor="su-team">
              <Input id="su-team" maxLength={100} value={d.team} placeholder="Optional" onChange={set('team')} />
            </Field>
          )}
          {asks('playWith') && (
            <Field label="Play with (optional)" htmlFor="su-play-with">
              <Input id="su-play-with" maxLength={200} value={d.playWith} placeholder="Callsign or name" onChange={set('playWith')} />
            </Field>
          )}
        </div>
        {asks('emergencyContact') && (
          <Field label="Emergency contact" htmlFor="su-emergency" required hint="Only the organizer sees this.">
            <Input id="su-emergency" required maxLength={200} value={d.emergencyContact} placeholder="Name and phone" onChange={set('emergencyContact')} />
          </Field>
        )}
      </fieldset>

      {view.waiverUrl && (
        <a href={view.waiverUrl} target="_blank" rel="noreferrer noopener" data-testid="waiver-link"
          className="mt-5 inline-flex items-center gap-1 text-[15px] font-semibold text-link no-underline hover:underline">
          Read {view.fieldName ?? 'the field'}'s waiver (you sign it at the gate) <ExternalLink size={14} aria-hidden />
        </a>
      )}
      <p className="mb-0 mt-3 text-[13.5px] text-muted">Bought a ticket on our site? You're already on the list: check your email.</p>

      {error && <Note tone="error" className="mt-3">{error}</Note>}

      <Button type="submit" block className="mt-3 h-12" disabled={busy}>
        {busy ? 'Working…' : 'Continue: confirm my email'}
      </Button>

      {/* WHO SEES WHAT, said before anybody types anything. */}
      <p className="mb-0 mt-4 text-[13.5px] text-muted" data-testid="who-sees-what">
        Players on your side see your name, callsign, team and squad. The organizer and your leaders see your email.
      </p>
    </form>
  )
}
