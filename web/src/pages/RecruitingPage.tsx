import { useState } from 'react'
import { ShareRow } from '@/components/ShareRow'
import { useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Copy, Eye, Link2, QrCode, Send, Upload, UserPlus, Users } from 'lucide-react'
import { Button, Card, Chip, Note } from '@/components/ui'
import { del, get, patch, post, type RecruitingView } from '@/lib/api'

/**
 * Recruiting, board E04 (#1003).
 *
 * The page the leader lives on while a side fills up. The sidebar around it belongs to #1009, so
 * this renders the panel only.
 */
export function RecruitingPage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const key = ['recruiting', planId]

  const { data, isError } = useQuery({
    queryKey: key,
    queryFn: () => get<RecruitingView>(`/plans/${planId}/recruiting`),
    enabled: !!planId,
  })

  const refresh = (next: RecruitingView) => qc.setQueryData(key, next)

  const openLink = useMutation({
    mutationFn: () => post<RecruitingView>(`/plans/${planId}/recruiting/link`),
    onSuccess: refresh,
  })
  const closeLink = useMutation({
    mutationFn: () => del<RecruitingView>(`/plans/${planId}/recruiting/link`),
    onSuccess: refresh,
  })
  const settings = useMutation({
    mutationFn: (body: Partial<Pick<RecruitingView, 'cap' | 'waitlistWhenFull' | 'approveOffListJoins'>>) =>
      patch<RecruitingView>(`/plans/${planId}/recruiting/settings`, body),
    onSuccess: refresh,
  })

  const frame = (inner: React.ReactNode) => (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">{inner}</main>
  )
  if (isError) return frame(<Note tone="error">Recruiting could not be loaded.</Note>)
  if (!data) return frame(<div data-testid="recruiting-loading" className="h-40" aria-busy="true" />)

  return (
    /* The house page container, the same one My plans uses. Without it the title sits flush
     * against the window edge and the header buttons run off the right at 1440. */
    <main data-testid="recruiting" className="mx-auto flex w-full max-w-[1120px] flex-col gap-4 px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <Header view={data} onClose={() => closeLink.mutate()} />
      <LinkCard view={data} onOpen={() => openLink.mutate()} busy={openLink.isPending} />

      <div className="grid gap-4 lg:grid-cols-2">
        <BringYourOwnRoster />
        <Places view={data} onChange={(b) => settings.mutate(b)} />
      </div>

      <Note tone="info">
        Imports and link joins are one list: the same email is one player. Waivers are the event's;
        add a waiver question only if this side needs its own.
      </Note>
    </main>
  )
}

/** The counts under the title. Each one is a number a leader acts on, so each is plain. */
function Header({ view, onClose }: { view: RecruitingView; onClose: () => void }) {
  const bits = [
    `${view.onTheSide} on ${view.sideName}`,
    view.waitingForApproval > 0 &&
      `${view.waitingForApproval} link ${view.waitingForApproval === 1 ? 'join' : 'joins'} waiting for approval`,
    view.placesToClaim > 0 && `${view.placesToClaim} places to claim`,
    view.closesAt &&
      `link closes ${formatClose(view.closesAt)}${view.closesFollowsEvent ? ' (follows the event dates)' : ''}`,
  ].filter(Boolean) as string[]

  return (
    <div className="flex flex-wrap items-start justify-between gap-3">
      <div className="min-w-0">
        <h1 className="text-[26px] font-bold tracking-tight">Recruiting</h1>
        <p data-testid="recruiting-counts" className="mt-1 text-[13px] text-muted">
          {bits.join(' · ')}
        </p>
      </div>
      <div className="flex shrink-0 flex-wrap gap-2">
        <Button variant="ghost">
          <Send size={15} aria-hidden /> Email last time's players
        </Button>
        {view.isOpen && <Button onClick={onClose}>Close the link</Button>}
      </div>
    </div>
  )
}

function LinkCard({ view, onOpen, busy }: { view: RecruitingView; onOpen: () => void; busy: boolean }) {
  const [copied, setCopied] = useState(false)
  const url = view.slug ? `${window.location.host}/plan/join/${view.slug}` : null

  async function copy() {
    if (!url) return
    try {
      await navigator.clipboard.writeText(`https://${url}`)
      setCopied(true)
      setTimeout(() => setCopied(false), 2000)
    } catch {
      /* Some app views refuse the clipboard. The link is selectable text, so it is still usable. */
    }
  }

  if (!view.slug) {
    return (
      <Card className="flex flex-col items-start gap-3 p-5">
        <h2 className="text-[15px] font-semibold">No {view.sideName} link yet</h2>
        <p className="text-[13px] text-muted">
          A join link lets people put themselves on the side. You decide who gets in.
        </p>
        <Button onClick={onOpen} disabled={busy}>
          <Link2 size={15} aria-hidden /> Make the link
        </Button>
      </Card>
    )
  }

  return (
    <Card className="flex flex-col gap-4 p-5">
      <div className="flex flex-wrap items-center gap-3">
        <Chip tone={view.isOpen ? 'green' : 'neutral'}>{view.isOpen ? 'Open' : 'Closed'}</Chip>
        <h2 className="text-[15px] font-semibold">{view.sideName} link</h2>
        {view.openCount > 0 && (
          <span className="text-[13px] text-muted">Opened {view.openCount.toLocaleString()} times</span>
        )}
      </div>

      <div className="flex items-center gap-2 rounded-[10px] border border-line bg-raised px-3 py-2">
        <code data-testid="join-link" className="min-w-0 flex-1 truncate font-mono text-[13px]">
          {url}
        </code>
        <button
          type="button"
          onClick={copy}
          aria-label="Copy the join link"
          /* A TOUCH TARGET, not just an icon (review 2, Minor 25; WCAG 2.2 2.5.8). 16 px of icon plus
             padding was 28 px square. 32 px with a mouse (the rule asks for 24), 44 px on a phone. */
          className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-md text-muted hover:bg-raised hover:text-fg md:h-8 md:w-8"
        >
          {copied ? <Check size={16} aria-hidden /> : <Copy size={16} aria-hidden />}
        </button>
      </div>

      <ShareRow
        url={url ?? ''}
        sideName={view.sideName}
        eventName={view.eventName ?? null}
        startsOn={view.startsOn ?? null}
      />

      <div className="flex flex-wrap gap-2">
        <Button variant="ghost" onClick={copy}>
          <Copy size={15} aria-hidden /> Copy link
        </Button>
        <Button variant="ghost">
          <QrCode size={15} aria-hidden /> QR code
        </Button>
        <Button variant="ghost">
          <Eye size={15} aria-hidden /> Preview the join page
        </Button>
      </div>
    </Card>
  )
}

function BringYourOwnRoster() {
  const rows = [
    { icon: Upload, title: 'Ticket export (Excel or CSV)', hint: "Best: names and emails; filter to this side" },
    { icon: Users, title: 'Paste names', hint: 'From a Facebook event, group post or group chat' },
    { icon: UserPlus, title: 'Add one player', hint: 'For co-leaders and late additions' },
  ]
  return (
    <Card className="flex flex-col gap-4 p-5">
      <h2 className="text-[15px] font-semibold">Bring your own roster</h2>
      <ul className="flex flex-col gap-3">
        {rows.map(({ icon: Icon, title, hint }) => (
          <li key={title} className="flex items-start gap-3">
            <span className="mt-0.5 grid h-9 w-9 shrink-0 place-items-center rounded-[10px] bg-raised text-muted">
              <Icon size={17} aria-hidden />
            </span>
            <span className="min-w-0">
              <span className="block text-[14px] font-medium">{title}</span>
              <span className="block text-[12.5px] text-muted">{hint}</span>
            </span>
          </li>
        ))}
      </ul>
    </Card>
  )
}

function Places({
  view,
  onChange,
}: {
  view: RecruitingView
  onChange: (b: Partial<Pick<RecruitingView, 'cap' | 'waitlistWhenFull' | 'approveOffListJoins'>>) => void
}) {
  const pct = view.cap ? Math.min(100, Math.round((view.onTheSide / view.cap) * 100)) : 0

  return (
    <Card className="flex flex-col gap-4 p-5">
      <h2 className="text-[15px] font-semibold">Places</h2>

      <p data-testid="places-count" className="font-mono text-[30px] leading-none tracking-tight">
        {view.onTheSide}
        {view.cap !== null && <span className="text-muted"> / {view.cap}</span>}
      </p>

      {view.cap !== null && (
        <div className="h-1.5 overflow-hidden rounded-full bg-raised" role="presentation">
          <div className="h-full rounded-full bg-button" style={{ width: `${pct}%` }} />
        </div>
      )}

      <p className="text-[12.5px] text-muted">Your own cap. Tickets are bought from the event, not here.</p>

      <Toggle
        checked={view.waitlistWhenFull}
        onChange={(v) => onChange({ waitlistWhenFull: v })}
        label="Waitlist when the side is full"
        hint="An offer lasts 48 hours, or until the link closes or the side is sent to Tracking, whichever is sooner."
      />
      <Toggle
        checked={view.approveOffListJoins}
        onChange={(v) => onChange({ approveOffListJoins: v })}
        label="Approve link joins not on your imported list"
        hint="Imported emails get in at once. Others wait and see nothing of the plan until a co-leader approves."
      />
    </Card>
  )
}

function Toggle({
  checked,
  onChange,
  label,
  hint,
}: {
  checked: boolean
  onChange: (v: boolean) => void
  label: string
  hint: string
}) {
  return (
    <label className="flex cursor-pointer items-start gap-3">
      <input
        type="checkbox"
        checked={checked}
        onChange={(e) => onChange(e.target.checked)}
        className="mt-0.5 h-[18px] w-[18px] shrink-0 accent-button"
      />
      <span className="min-w-0">
        <span className="block text-[14px] font-medium">{label}</span>
        <span className="block text-[12.5px] text-muted">{hint}</span>
      </span>
    </label>
  )
}

/** "Thu Dec 10, 23:59", as the board writes it. */
function formatClose(iso: string) {
  const d = new Date(iso)
  const day = d.toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' })
  const time = d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', hour12: false })
  return `${day}, ${time}`
}
