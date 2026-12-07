import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Copy, Mail } from 'lucide-react'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, get, post, type Announcement, type AudienceKey, type ComposeView, type Delivery } from '@/lib/api'
import { cn } from '@/lib/utils'
import { MAX_SEGMENTS, facebookCopy, groupTextCopy, type CopySource } from '@/lib/announceCopy'

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const day = (iso: string) => {
  const d = new Date(iso)
  return `${MONTHS[d.getMonth()]} ${d.getDate()}`
}

/** The Sent list names the audience the way the chips did when it was sent. */
function audienceLabel(key: AudienceKey, shortName: string) {
  switch (key) {
    case 'leaders':
      return 'Leaders only'
    case 'coLeaders':
      return 'Co-leaders'
    case 'notInSquad':
      return 'Not in a squad yet'
    default:
      return `Everyone on ${shortName}`
  }
}

/**
 * Announcements, board CM1 (#1034). The plan sidebar around it is #1009's, so this is the panel on
 * its own until that lands.
 *
 * Email goes only to people who claimed their place with a BLUFOR account: a pasted address nobody
 * claimed is never mailed from our domain. The count line says how many that leaves out, so the
 * leader knows to post it in their group as well.
 */
export function AnnouncementsPage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const online = useOnline()
  const compose = useQuery({ queryKey: ['announce', planId, 'compose'], queryFn: () => get<ComposeView>(`/plans/${planId}/announcements/compose`), enabled: !!planId })
  const sent = useQuery({ queryKey: ['announce', planId, 'sent'], queryFn: () => get<Announcement[]>(`/plans/${planId}/announcements`), enabled: !!planId })

  const [audience, setAudience] = useState<AudienceKey>('everyone')
  const [subject, setSubject] = useState('')
  const [body, setBody] = useState('')
  const [fromDraft, setFromDraft] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const [copyOpen, setCopyOpen] = useState(false)
  const subjectRef = useRef<HTMLInputElement>(null)

  /* A moved date offers its draft once, into an empty form. Anything the leader already typed wins:
   * replacing their words with ours would be the one thing worse than offering nothing. */
  const draft = compose.data?.factsDraft
  useEffect(() => {
    if (draft && !subject && !body && !fromDraft) {
      setSubject(draft.subject)
      setBody(draft.body)
      setFromDraft(true)
    }
  }, [draft, subject, body, fromDraft])

  const c = compose.data
  const chosen = c?.audiences.find((a) => a.key === audience)
  const count = chosen?.emailCount ?? 0

  async function send(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    setDone(null)
    try {
      const r = await post<{ blastId: string; recipientCount: number }>(`/plans/${planId}/announcements`, { subject, body, audience })
      setDone(`Sent to ${r.recipientCount} ${r.recipientCount === 1 ? 'person' : 'people'}.`)
      setSubject('')
      setBody('')
      setFromDraft(false)
      await qc.invalidateQueries({ queryKey: ['announce', planId] })
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'It was not sent.')
    } finally {
      setBusy(false)
    }
  }

  if (compose.isError || sent.isError)
    return (
      <main className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
        <Note tone="error">Announcements could not be loaded.</Note>
      </main>
    )

  return (
    <main data-testid="announcements" className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="m-0 text-[28px] font-bold">Announcements</h1>
      <p className="mb-0 mt-2 text-[15px] text-muted">
        Write it once: copy it into your Facebook group or group text, and Planning emails it too. On game day, use orders in
        BLUFOR Tracking.
      </p>

      <div className="mt-8 grid gap-4 lg:grid-cols-[1.5fr_1fr]">
        <Card className="p-6">
          <h2 className="m-0 text-[17px] font-semibold">New announcement</h2>
          {!c ? (
            <div className="mt-4 h-64" aria-busy="true" />
          ) : (
            <form onSubmit={send} className="mt-4 flex flex-col gap-5">
              <fieldset className="m-0 border-0 p-0">
                <legend className="mb-2 text-[13px] font-medium text-fg/90">To</legend>
                <div className="flex flex-wrap gap-2" data-testid="audiences">
                  {c.audiences.map((a) => (
                    <button
                      key={a.key}
                      type="button"
                      aria-pressed={audience === a.key}
                      onClick={() => setAudience(a.key)}
                      className={cn(
                        'h-9 whitespace-nowrap rounded-full border px-4 text-[14px] font-semibold',
                        audience === a.key ? 'border-link bg-info-bg text-link' : 'border-line bg-panel text-fg hover:bg-raised',
                      )}
                    >
                      {a.label}
                    </button>
                  ))}
                </div>
                <p className="mb-0 mt-3 text-[13.5px] text-muted" data-testid="audience-count">
                  Copy for anywhere · email to {count} {audience === 'everyone' ? `${c.shortName} players` : count === 1 ? 'person' : 'people'}
                  {c.noAccountYet > 0 && ` · ${c.noAccountYet} on ${c.shortName} have no BLUFOR account yet, so only a copy reaches them`}
                </p>
              </fieldset>

              <Field label="Subject" htmlFor="announce-subject">
                <Input id="announce-subject" ref={subjectRef} value={subject} maxLength={200} onChange={(e) => setSubject(e.target.value)} />
              </Field>
              <Field label="Message" htmlFor="announce-body">
                <textarea
                  id="announce-body"
                  value={body}
                  maxLength={20000}
                  rows={7}
                  onChange={(e) => setBody(e.target.value)}
                  className="w-full rounded-[8px] border border-control bg-ink px-3 py-2.5 text-[15px] text-fg outline-none focus:border-2 focus:border-link focus:px-[11px]"
                />
              </Field>
              {fromDraft && (
                <div>
                  <Chip className="max-w-full">From an event facts change</Chip>
                </div>
              )}
              {error && <Note tone="error">{error}</Note>}
              {done && <Note tone="info">{done}</Note>}
              <div className="flex flex-wrap items-center justify-between gap-3">
                <Button type="button" disabled={!subject.trim() || !body.trim()} onClick={() => setCopyOpen((o) => !o)} aria-expanded={copyOpen}>
                  <Copy size={16} aria-hidden /> Copy for Facebook group / group text
                </Button>
                <Button type="submit" variant="ghost" disabled={busy || !online || count === 0 || !subject.trim() || !body.trim()}>
                  <Mail size={16} aria-hidden /> {busy ? 'Sending…' : `Also email ${count} ${audience === 'everyone' ? 'players' : count === 1 ? 'person' : 'people'}`}
                </Button>
              </div>
              {copyOpen && subject.trim() && body.trim() && (
                <CopyPanel source={{ subject, body, sideName: c.sideName, link: planLink(planId) }} />
              )}
            </form>
          )}
        </Card>

        <Card className="p-6" data-testid="sent">
          {sent.data && sent.data.length === 0 ? (
            <div data-testid="nothing-sent">
              <span className="flex h-12 w-12 items-center justify-center rounded-[10px] bg-ink" aria-hidden>
                <Mail size={18} className="text-muted" />
              </span>
              <h2 className="mb-0 mt-5 text-[17px] font-semibold">Nothing sent yet</h2>
              <p className="mb-0 mt-2 text-[14px] text-muted">
                Write it once: copy it for your Facebook group or group text, and Planning emails it too.
              </p>
              <Button type="button" className="mt-6" onClick={() => subjectRef.current?.focus()}>
                Write one
              </Button>
            </div>
          ) : !sent.data ? (
            <div className="h-40" aria-busy="true" />
          ) : (
            <>
              <h2 className="m-0 text-[17px] font-semibold">Sent</h2>
              <ul className="m-0 mt-3 list-none p-0" data-testid="sent-rows">
                {sent.data.map((a) => (
                  <SentRow key={a.id} planId={planId} a={a} shortName={c?.shortName ?? ''} sideName={c?.sideName ?? ''} />
                ))}
              </ul>
              <p className="mb-0 mt-4 text-[13px] text-muted">
                Players with an account change their own email in Settings; you can fix only imported addresses.
              </p>
            </>
          )}
        </Card>
      </div>
    </main>
  )
}

function SentRow({ planId, a, shortName, sideName }: { planId: string; a: Announcement; shortName: string; sideName: string }) {
  const [open, setOpen] = useState(false)
  const [copyOpen, setCopyOpen] = useState(false)
  const who = useQuery({
    queryKey: ['announce', planId, 'deliveries', a.id],
    queryFn: () => get<Delivery[]>(`/plans/${planId}/announcements/${a.id}/deliveries`),
    enabled: open,
  })

  return (
    <li className="border-b border-line py-3 last:border-b-0">
      <div className="flex items-start justify-between gap-3">
        <div className="text-[15px] font-semibold">{a.subject}</div>
        <button type="button" className="shrink-0 text-[13.5px] text-link hover:underline" onClick={() => setCopyOpen((o) => !o)} aria-expanded={copyOpen} aria-label={`Copy ${a.subject}`}>
          {copyOpen ? 'Hide copy' : 'Copy'}
        </button>
      </div>
      <div className="text-[13.5px] text-muted">
        {audienceLabel(a.audience, shortName)} · {day(a.sentAt)}
      </div>
      <div className="mt-0.5 flex flex-wrap items-center gap-x-3 text-[13.5px]">
        {a.sending ? (
          <span className="text-muted">Sending to {a.recipientCount ?? 0}…</span>
        ) : (
          a.delivered !== null && (
            <span className={(a.failed ?? 0) > 0 ? 'text-warn' : 'text-ok'}>
              {a.delivered} delivered{(a.failed ?? 0) > 0 && ` · ${a.failed} failed`}
            </span>
          )
        )}
        {!a.sending && a.delivered !== null && (
          <button type="button" className="text-link hover:underline" onClick={() => setOpen((o) => !o)} aria-expanded={open}>
            {open ? 'Hide' : (a.failed ?? 0) > 0 ? `See the ${a.failed} failed` : 'See who'}
          </button>
        )}
      </div>
      {copyOpen && <CopyPanel source={{ subject: a.subject, body: a.body, sideName, link: planLink(planId) }} />}
      {open && who.data && (
        <ul className="m-0 mt-2 list-none p-0 text-[13px]" data-testid={`deliveries-${a.id}`}>
          {who.data.map((d) => (
            <li key={d.address} className="flex flex-wrap gap-x-2 py-0.5">
              <span className={d.status === 'failed' ? 'text-warn' : 'text-ok'}>{d.status === 'failed' ? 'Failed' : 'Delivered'}</span>
              <span className="break-all">{d.address}</span>
              {d.error && <span className="text-muted">({d.error})</span>}
            </li>
          ))}
        </ul>
      )}
    </li>
  )
}

/* THE LINK IN A COPY is the plan's own page, not the join link: the people reading a group post or
 * a group text are mostly on the side already, and the plan page checks who is asking. Nothing from
 * the roster goes in the copy itself (#1035). */
const planLink = (planId: string) => `${window.location.origin}/plan/plans/${planId}`

/**
 * The two copies for the channels Hex named (#1035): a Facebook group post, and a short group text.
 * The group text says how many texts it costs, and says so plainly when it is over two.
 */
function CopyPanel({ source }: { source: CopySource }) {
  const fb = facebookCopy(source)
  const sms = groupTextCopy(source)
  const [copied, setCopied] = useState<string | null>(null)

  async function copy(text: string, what: string) {
    try {
      await navigator.clipboard.writeText(text)
      setCopied(what)
    } catch {
      /* Some app views refuse the clipboard. The text is on screen and selectable, so it still works. */
    }
  }

  const texts = sms.size.segments === 1 ? '1 text' : `${sms.size.segments} texts`
  const smsNote = sms.longer
    ? `Longer than ${MAX_SEGMENTS} texts (${texts}). Some phones split it; shorten the subject to fix it.`
    : sms.shortened
      ? `Cut to fit ${MAX_SEGMENTS} texts (${texts}); the link has the rest.`
      : `Fits in ${texts}.`

  return (
    <div className="mt-2 grid gap-3 md:grid-cols-2" data-testid="copy-panel">
      <div className="rounded-[10px] border border-line bg-ink p-3">
        <div className="text-[13px] font-semibold">For your Facebook group</div>
        <pre className="mt-2 max-h-48 overflow-auto whitespace-pre-wrap break-words font-sans text-[13px] text-fg" data-testid="copy-facebook">{fb}</pre>
        <Button type="button" variant="ghost" className="mt-2" onClick={() => copy(fb, 'facebook')}>
          {copied === 'facebook' ? <Check size={16} aria-hidden /> : <Copy size={16} aria-hidden />} {copied === 'facebook' ? 'Copied' : 'Copy for your Facebook group'}
        </Button>
      </div>
      <div className="rounded-[10px] border border-line bg-ink p-3">
        <div className="text-[13px] font-semibold">For a group text</div>
        <pre className="mt-2 max-h-48 overflow-auto whitespace-pre-wrap break-words font-sans text-[13px] text-fg" data-testid="copy-sms">{sms.text}</pre>
        <p className={cn('mb-0 mt-1 text-[12.5px]', sms.longer ? 'text-warn' : 'text-muted')} data-testid="copy-sms-size">
          {smsNote}
        </p>
        <Button type="button" variant="ghost" className="mt-2" onClick={() => copy(sms.text, 'sms')}>
          {copied === 'sms' ? <Check size={16} aria-hidden /> : <Copy size={16} aria-hidden />} {copied === 'sms' ? 'Copied' : 'Copy for a group text'}
        </Button>
      </div>
    </div>
  )
}
