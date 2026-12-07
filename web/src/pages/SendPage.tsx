import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, Check, Clock, Flag, Info, ListOrdered, Map as MapIcon, QrCode, Shield, Users, XCircle, type LucideIcon } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { ApiError, get, type OwnedGame, type SendCheck, type SendCheckRow } from '@/lib/api'
import { cn } from '@/lib/utils'

const PREVIEW_ICON: Record<string, LucideIcon> = {
  game: Flag,
  start: Clock,
  coLeaders: Shield,
  roster: Users,
  map: MapIcon,
  firstOrder: ListOrdered,
  emails: QrCode,
}

const STATE_ICON = {
  ok: { Icon: Check, className: 'text-ok', label: 'Ready' },
  warn: { Icon: AlertTriangle, className: 'text-warn', label: 'To look at' },
  fail: { Icon: XCircle, className: 'text-err', label: 'Fix before sending' },
} as const

/**
 * G01, the send check and preview (#1050). The left column says what must be right (required rows, each
 * ok or failing) and what is worth a look (recommended rows); the right column says what BLUFOR Tracking's
 * game will get and what stays in Planning.
 *
 * Everything here is the server's answer (`SendCheckService`): the rows, the counts and the wording. The
 * same answer draws the readiness bar on My plans and feeds the assistant's `get_send_readiness`, so the
 * three cannot disagree. A failing required row blocks the send; a row to look at does not.
 *
 * "Continue" is drawn and stays off: the confirm step it opens (G02) is a later issue, and a button that
 * did nothing would be worse than one that says it is not open.
 */
export function SendPage() {
  const { planId = '' } = useParams()
  const check = useQuery({ queryKey: ['send-check', planId], queryFn: () => get<SendCheck>(`/plans/${planId}/send/check`), enabled: !!planId })
  // A person's own games live in Tracking, so this asks it with their session. Failing must not hide the check.
  const games = useQuery({
    queryKey: ['send-games', planId],
    queryFn: () => get<{ games: OwnedGame[] }>(`/plans/${planId}/send/games`),
    enabled: !!planId,
    retry: false,
  })
  const [into, setInto] = useState('new')
  const [when, setWhen] = useState<'now' | 'evening'>('evening')

  if (check.isError) {
    const noAccess = check.error instanceof ApiError && (check.error.status === 403 || check.error.status === 404)
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6">
        <Note tone="error">{noAccess ? 'Only the faction leader and co-leaders can send the side.' : 'The check could not be loaded. Try again in a moment.'}</Note>
      </main>
    )
  }
  if (!check.data) return <div className="h-40" aria-busy="true" aria-label="Loading the check" data-testid="send-loading" />

  const c = check.data
  const side = c.heading.shortName
  const blocked = c.required.filter((r) => r.state === 'fail').length

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="send-page">
      <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">Send {side} to BLUFOR Tracking</h1>
      <p className="mt-2 max-w-[680px] text-[15px] text-muted">
        Creates {side}&rsquo;s game in BLUFOR Tracking from this plan. Only {side} is sent. Players play there, also without signal.
      </p>

      <div className="mt-6 grid gap-4 lg:grid-cols-[1.1fr_1fr]">
        <Card className="p-5 md:p-6" data-testid="check">
          <h2 className="m-0 text-[18px] font-bold">Check</h2>
          <p className="m-0 mt-1 text-[13.5px] text-muted" data-testid="readiness-text">{c.readiness.text}</p>

          <Group title="Required" rows={c.required} planId={planId} />
          {c.recommended.length > 0 && <Group title="Recommended" rows={c.recommended} planId={planId} />}

          <div role="radiogroup" aria-labelledby="send-into" className="mt-6 border-t border-line pt-5">
            <h3 id="send-into" className="m-0 mb-2 text-[16px] font-bold">Send into</h3>
            <Radio name="into" checked={into === 'new'} onChange={() => setInto('new')}>
              A new Tracking game
            </Radio>
            {games.data?.games.map((g) => (
              <Radio key={g.id} name="into" checked={into === g.id} onChange={() => setInto(g.id)}>
                A Tracking game you own: {g.name} ({shortDate(g.startsAt)})
              </Radio>
            ))}
            {games.isError && (
              <p className="mt-1 text-[13px] text-muted" data-testid="games-error">
                Your Tracking games could not be loaded, so only a new game is offered.
              </p>
            )}
          </div>

          <div role="radiogroup" aria-labelledby="send-when" className="mt-5">
            <h3 id="send-when" className="m-0 mb-2 text-[16px] font-bold">When</h3>
            <div className="flex flex-wrap gap-x-6 gap-y-1">
              <Radio name="when" checked={when === 'now'} onChange={() => setWhen('now')}>
                Now
              </Radio>
              <Radio name="when" checked={when === 'evening'} onChange={() => setWhen('evening')}>
                The evening before, 18:00 (moves with the date)
              </Radio>
            </div>
          </div>

          <Button className="mt-6 w-full" disabled data-testid="continue" title={blocked > 0 ? 'Fix the required rows first' : 'Sending opens in a later update'}>
            Continue
          </Button>
          <p className="m-0 mt-2 text-center text-[13px] text-muted" data-testid="continue-note">
            {blocked > 0
              ? `Fix ${blocked === 1 ? 'the 1 required row' : `the ${blocked} required rows`} marked above first.`
              : 'Everything required is ready. Sending is not open yet.'}
          </p>
        </Card>

        <div className="flex flex-col gap-4">
          <Card className="p-5 md:p-6" data-testid="preview">
            <h2 className="m-0 text-[18px] font-bold">What {side}&rsquo;s game in BLUFOR Tracking gets</h2>
            <ul className="m-0 mt-3 list-none p-0">
              {c.preview.map((p) => {
                const Icon = PREVIEW_ICON[p.key] ?? Info
                return (
                  <li key={p.key} className="flex gap-3 border-t border-line py-3 first:border-t-0 first:pt-0">
                    <span className="grid h-9 w-9 shrink-0 place-items-center rounded-[8px] bg-raised text-fg">
                      <Icon size={18} aria-hidden />
                    </span>
                    <div>
                      <div className="text-[15px] font-semibold">{p.title}</div>
                      <div className="text-[13.5px] text-muted">{p.detail}</div>
                    </div>
                  </li>
                )
              })}
            </ul>
          </Card>

          <Card className="border-line bg-bg p-5" data-testid="not-sent">
            <div className="text-[11.5px] font-bold uppercase tracking-wider text-muted">Not sent</div>
            <p className="m-0 mt-2 text-[14px] text-muted">
              Tracking gets each player&rsquo;s email to match their account. Never sent:{' '}
              {c.notSent.map((n) => n.label.toLowerCase()).join(', ')}.
            </p>
            {c.notSent.some((n) => n.detail) && (
              <ul className="m-0 mt-3 list-none border-t border-line p-0 pt-3 text-[13.5px]" data-testid="held-back">
                {c.notSent.filter((n) => n.detail).map((n) => (
                  <li key={n.key}>
                    <span className="font-semibold">{n.label}:</span> <span className="text-muted">{n.detail}</span>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>
      </div>
    </main>
  )
}

function Group({ title, rows, planId }: { title: string; rows: SendCheckRow[]; planId: string }) {
  return (
    <section className="mt-5" aria-label={title}>
      <h3 className="m-0 mb-1 text-[11.5px] font-bold uppercase tracking-wider text-muted">{title}</h3>
      <ul className="m-0 list-none p-0">
        {rows.map((r) => (
          <Row key={r.key} row={r} planId={planId} />
        ))}
      </ul>
    </section>
  )
}

function Row({ row, planId }: { row: SendCheckRow; planId: string }) {
  const { Icon, className, label } = STATE_ICON[row.state]
  return (
    <li className="flex gap-3 border-t border-line py-3 first:border-t-0" data-testid={`row-${row.key}`} data-state={row.state}>
      <Icon size={18} aria-label={label} className={cn('mt-0.5 shrink-0', className)} />
      <div className="min-w-0 flex-1">
        <div className="text-[15px] font-semibold">{row.title}</div>
        <div className="text-[13.5px] text-muted">{row.detail}</div>
        {row.items.length > 0 && (
          <div className="mt-1 text-[13px] text-muted" data-testid={`items-${row.key}`}>
            {row.items.join(' · ')}
          </div>
        )}
      </div>
      {row.actionLabel && row.actionPath && (
        <Link to={`/plans/${planId}/${row.actionPath}`} className="shrink-0 self-start text-[14px] text-link hover:underline">
          {row.actionLabel}
        </Link>
      )}
    </li>
  )
}

function Radio({ name, checked, onChange, children }: { name: string; checked: boolean; onChange: () => void; children: React.ReactNode }) {
  return (
    <label className="flex cursor-pointer items-center gap-2 py-1 text-[15px]">
      <input type="radio" name={name} checked={checked} onChange={onChange} className="h-4 w-4 accent-[var(--color-link)]" />
      <span>{children}</span>
    </label>
  )
}

function shortDate(iso: string) {
  const d = new Date(iso)
  return d.toLocaleString('en-US', { month: 'short', day: 'numeric' })
}
