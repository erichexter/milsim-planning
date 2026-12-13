import { useState } from 'react'
import { useNavigate } from 'react-router'
import { enter } from '../lib/tracking'
import { post } from '../lib/api'
import { keepJoinDetails } from '../lib/joinDetails'

type Props = {
  slug: string
  sideName: string
  isOpen: boolean
  invitedBy: string | null
  /** A join that worked at once (an account that is already confirmed). The page shows P04 in place. */
  onJoined?: () => void
  /** A full side with a waitlist (#1401): the same form, and the player is told it is the WAITLIST, not a place. */
  waitlist?: boolean
}

/** P01 step 2. The password rule is Tracking's, and the form says it before it is broken. */
const MIN_PASSWORD = 10

export function JoinForm({ slug, sideName, isOpen, invitedBy, onJoined, waitlist = false }: Props) {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [callsign, setCallsign] = useState('')
  const [team, setTeam] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (!isOpen) {
    return (
      <p className="mt-4 text-sm text-muted" data-testid="join-closed">
        This link is closed, so nobody can join through it now. Ask{' '}
        {invitedBy ?? 'a leader'} whether the side is still taking people.
      </p>
    )
  }

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setError(null)
    setBusy(true)
    try {
      /* ONE STEP, as the board says: "New or returning: use the email you signed up with."
         A player at a phone in a Facebook browser must not have to work out which button
         they are. Tracking decides whether this makes an account or signs them in. */
      await enter(email.trim(), password)

      /* The join is attempted straight away, so a returning player who is already confirmed
         lands on their side without a second screen. An unconfirmed account is refused here
         by the #990 gate, which is what sends them to confirm their email. */
      const details = { name: name.trim(), callsign: callsign.trim(), team: team.trim() }
      try {
        await post(`/join/${slug}`, details)
        /* P04 on this page, with the app links (#1385), not My plans. */
        if (onJoined) onJoined()
        else navigate(`/join/${encodeURIComponent(slug)}`)
        return
      } catch {
        /* Not an error a player should read. The usual reason is an address that is not
           confirmed yet, and the next screen is the one that fixes it. That screen finishes the
           join, so it needs what was typed here (#1382): without it the row got the email as the
           name and no callsign. */
        keepJoinDetails(slug, details)
        navigate(`/confirm-email?join=${encodeURIComponent(slug)}${waitlist ? '&waitlist=1' : ''}`)
        return
      }
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'That did not work. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="mt-4 flex flex-col gap-4" onSubmit={(e) => void submit(e)} data-testid="join-form-fields">
      {waitlist && (
        <p className="m-0 rounded-control border border-line border-l-4 border-l-warn bg-raised p-3 text-sm text-fg" data-testid="waitlist-note">
          {sideName} is full. This puts you on {sideName}'s waitlist, not on the side. We email you if a place opens.
        </p>
      )}
      <fieldset className="flex min-w-0 flex-col gap-3" disabled={busy}>
        <legend className="text-xs font-semibold uppercase tracking-wide text-muted">
          1 Your BLUFOR account
        </legend>
        <label className="flex flex-col gap-1 text-sm">
          Email
          <input
            type="email" required value={email} autoComplete="email"
            onChange={(e) => { setEmail(e.target.value) }}
            placeholder="you@example.com"
            className="rounded-chip border border-line bg-raised px-3 py-2 text-fg"
          />
        </label>
        <label className="flex flex-col gap-1 text-sm">
          Password
          <input
            type="password" required minLength={MIN_PASSWORD} value={password}
            autoComplete="current-password"
            onChange={(e) => { setPassword(e.target.value) }}
            placeholder={`${MIN_PASSWORD} characters or more`}
            className="rounded-chip border border-line bg-raised px-3 py-2 text-fg"
          />
        </label>
        <p className="text-xs text-muted">
          Have an account? Same form, we sign you in.
        </p>
      </fieldset>

      <fieldset className="flex min-w-0 flex-col gap-3" disabled={busy}>
        <legend className="text-xs font-semibold uppercase tracking-wide text-muted">
          2 For {sideName}
        </legend>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm">
            Name *
            <input
              required value={name} onChange={(e) => { setName(e.target.value) }}
              className="rounded-chip border border-line bg-raised px-3 py-2 text-fg"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm">
            Callsign *
            <input
              required value={callsign} onChange={(e) => { setCallsign(e.target.value) }}
              className="rounded-chip border border-line bg-raised px-3 py-2 font-mono text-fg"
            />
          </label>
        </div>
        <label className="flex flex-col gap-1 text-sm">
          Team
          <input
            value={team} onChange={(e) => { setTeam(e.target.value) }}
            placeholder="Optional"
            className="rounded-chip border border-line bg-raised px-3 py-2 text-fg"
          />
        </label>
      </fieldset>

      {error && <p className="text-sm text-err" data-testid="join-error">{error}</p>}

      <button
        type="submit" disabled={busy}
        className="rounded-chip bg-button px-4 py-2.5 text-sm font-medium text-ink disabled:opacity-50"
      >
        {busy ? 'Working…' : waitlist ? 'Continue: join the waitlist' : 'Continue: confirm my email'}
      </button>
    </form>
  )
}
