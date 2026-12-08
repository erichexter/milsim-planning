import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { Check, Copy } from 'lucide-react'
import { useState } from 'react'
import { Card } from '@/components/ui'
import { ShareRow } from '@/components/ShareRow'
import { usePlan } from '@/hooks/usePlan'
import { get, type RecruitingView } from '@/lib/api'

/**
 * C04, "Raven is ready" (#1008): where Plan my side ends. The link is live, the import has landed,
 * and these are the things worth doing next.
 *
 * EVERY ROW HERE POINTS SOMEWHERE THAT EXISTS. The board draws five next steps. Two have a page
 * today (places to claim, the map); the units builder is still an open pull request; the briefing
 * and "email the players" have neither a page nor an endpoint. A button to nowhere reads as a bug,
 * so those rows are not drawn until there is something behind them.
 */
export function ReadyPage() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const f = plan.facts
  const [copied, setCopied] = useState(false)

  /* The same query and key as the Recruiting page, so the two share one request and one cache. */
  const { data, isError } = useQuery({
    queryKey: ['recruiting', planId],
    queryFn: () => get<RecruitingView>(`/plans/${planId}/recruiting`),
    enabled: !!planId,
  })

  if (isError) {
    return <p className="p-6 text-sm text-err">The side could not be loaded.</p>
  }
  if (!data) return <p className="p-6 text-sm text-muted">Loading…</p>

  const short = f.shortName || f.sideName
  const url = data.slug ? `${window.location.host}/plan/join/${data.slug}` : null

  /* Only counts the server really holds. There is no record of whether anybody has been emailed,
     so this does not say "nobody emailed yet": a claim the data cannot back is worse than none. */
  const summary = [
    `${data.onTheSide} on ${short}`,
    `${data.placesToClaim} ${data.placesToClaim === 1 ? 'place' : 'places'} to claim`,
    data.isOpen ? 'your link is live' : 'your link is closed',
  ].join(' · ')

  async function copy() {
    if (!url) return
    try {
      await navigator.clipboard.writeText(url)
      setCopied(true)
      window.setTimeout(() => { setCopied(false) }, 2000)
    } catch {
      /* Refused in some in-app browsers. The link is on screen to select. */
    }
  }

  return (
    <main data-testid="ready" className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-8 md:pt-8">
      <h1 className="text-2xl font-bold text-fg">{short} is ready</h1>
      <p className="mt-1 text-sm text-muted" data-testid="ready-summary">{summary}</p>

      {url && (
        <Card className="mt-6 flex flex-col gap-4 p-5" data-testid="ready-link">
          <h2 className="text-[15px] font-semibold text-fg">Share {short}'s link where your people are</h2>
          <div className="flex items-center gap-2 rounded-note border border-line bg-raised px-3 py-2">
            <code className="min-w-0 flex-1 truncate font-mono text-[13px]" data-testid="ready-url">{url}</code>
            <button
              type="button"
              onClick={() => void copy()}
              aria-label="Copy the join link"
              /* A TOUCH TARGET, not just an icon (#1084, M2 review M3; WCAG 2.2 2.5.8). 16 px of icon plus
                 padding was 28 px square. 32 px with a mouse (the rule asks for 24), 44 px on a phone,
                 the same as the E04 copy button. */
              className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-chip text-muted hover:bg-raised hover:text-fg md:h-8 md:w-8"
            >
              {copied ? <Check size={16} aria-hidden /> : <Copy size={16} aria-hidden />}
            </button>
          </div>
          <ShareRow url={url} sideName={short} eventName={f.eventName} startsOn={f.startsOn} />
        </Card>
      )}

      <h2 className="mt-8 text-lg font-semibold text-fg">Next, when you are ready</h2>
      <ul className="mt-3 flex flex-col gap-3" data-testid="ready-next">
        {data.placesToClaim > 0 && (
          <NextRow
            testId="next-claims"
            title={`Send claim links to the ${data.placesToClaim} ${data.placesToClaim === 1 ? 'place' : 'places'}`}
            body="Attendees with no email: message each their own link"
            to={`/plans/${planId}/recruiting/places`}
            action="Claims"
          />
        )}
        <NextRow
          testId="next-map"
          title="Draw your AO"
          body="On Satellite; put the event's PDF map under it to trace"
          to={`/plans/${planId}/map`}
          action="Map"
        />
      </ul>
    </main>
  )
}

function NextRow({ title, body, to, action, testId }: {
  title: string; body: string; to: string; action: string; testId: string
}) {
  return (
    <li className="flex items-center justify-between gap-4 rounded-control border border-line bg-raised p-4" data-testid={testId}>
      <span>
        <span className="block font-medium text-fg">{title}</span>
        <span className="block text-sm text-muted">{body}</span>
      </span>
      <Link to={to} className="shrink-0 text-sm font-medium text-link">{action}</Link>
    </li>
  )
}
