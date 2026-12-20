import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router'
import { Printer } from 'lucide-react'
import { Note } from '@/components/ui'
import { usePlan } from '@/hooks/usePlan'
import { ApiError, get, type BriefingSection, type MyAssignment, type RadioChannel, type RadioView } from '@/lib/api'
import { eventDates } from '@/lib/eventDates'
import { Markdown } from '@/lib/markdown'

/**
 * The briefing on paper, board B04 (#1025): an A4 sheet in the light colour set. Leaders attach the PDF
 * to the Planning announcement, and it is the beta rollback if the app cannot be used.
 *
 * <b>Who sees what.</b> It reads the same two endpoints as the player view, and those endpoints filter by
 * role (the leaders' annex goes only to a squad leader or above). This page has no second filter and no
 * "print everything" mode, so a PDF made by a player never holds a leaders-only section. A staff reader gets
 * every published section from that endpoint, so the page itself prints only the sections for "everyone":
 * the sheet goes to the whole side, and a co-leaders' annex on it would go with it (#1248). Only PUBLISHED
 * text is printed, and it asks for `?view=published`: the plain list gives STAFF their draft text and draft
 * audience, so a leader who printed from it would hand out unpublished text.
 *
 * <b>Why a page and not a server PDF.</b> The browser's own print makes the PDF, and "Save as PDF" is the
 * only step a leader needs. The A4 size, the margins and the "page X of Y" come from CSS (`.brief-sheet`
 * and `@page brief` in index.css), so the e2e test prints the real page through Playwright and checks the
 * PDF it gets. On screen the sheet is drawn as paper on the dark app, so a leader sees what will print.
 *
 * <b>What the board shows that is left out, and why:</b> the "version 4" in the header (a briefing has no
 * version number yet), and the LEAD column of the comms table (a net has no lead field). Both would be
 * invented numbers or names; a leader could plan around them.
 */

const mhz = (c: RadioChannel) => c.frequencyMHz.toFixed(4)

function Mark() {
  // An SVG with its own fill: the paper rules drop every background colour, and a tile made with a
  // background would print as bare lime dots on white.
  return (
    <svg width="28" height="28" viewBox="0 0 24 24" aria-hidden>
      <rect width="24" height="24" rx="6" fill="#141C12" />
      <g fill="#C6F28A">
        <circle cx="12" cy="6" r="1.7" /><circle cx="8.6" cy="11.8" r="1.7" /><circle cx="15.4" cy="11.8" r="1.7" />
        <circle cx="5.2" cy="17.6" r="1.7" /><circle cx="12" cy="17.6" r="1.7" /><circle cx="18.8" cy="17.6" r="1.7" />
      </g>
    </svg>
  )
}

export function BriefingPrintPage() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const f = plan.facts

  const sections = useQuery({ queryKey: ['briefing-read', planId], queryFn: () => get<BriefingSection[]>(`/plans/${planId}/info-sections?view=published`), enabled: !!planId })
  const radio = useQuery({ queryKey: ['radio', planId], queryFn: () => get<RadioView>(`/plans/${planId}/radio`), enabled: !!planId })
  const me = useQuery({ queryKey: ['my-assignment', planId], queryFn: () => get<MyAssignment>(`/plans/${planId}/my-assignment`), enabled: !!planId })

  const frame = (inner: React.ReactNode) => <main className="brief-page mx-auto w-full max-w-[860px] px-4 pb-16 pt-6 md:px-6" data-testid="briefing-print">{inner}</main>

  if (sections.isError) {
    const refused = sections.error instanceof ApiError && sections.error.status === 404
    return frame(<Note tone="error">{refused ? 'You do not have a place on this side.' : 'The briefing could not be loaded.'}</Note>)
  }
  if (!sections.data || radio.isPending || me.isPending) return frame(<div className="h-40" aria-busy="true" />)

  // A draft is not the briefing: print what the readers have. And only the sections meant for the whole
  // side: the sheet is the announcement attachment, so a leaders' or co-leaders' section on it would go to
  // every player (M2, #1248). Staff are given those sections by the reader view, so the filter is here.
  const published = sections.data.filter((s) => s.publishedAt !== null)
  const list = published.filter((s) => s.audience === 'everyone')
  const leftOut = published.length - list.length
  const nets = radio.data?.nets ?? []
  const assignment = me.data
  const printed = new Date().toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
  const dates = eventDates(f.startsOn, f.endsOn)
  const where = [dates, f.fieldName].filter(Boolean).join(' · ')
  const unit = assignment?.isAssigned
    ? [assignment.callsign, [assignment.platoon?.name, assignment.squad?.name].filter(Boolean).join(' · ')].filter(Boolean).join(', ')
    : ''
  const licensed = nets.flatMap((n) => [n.primary, n.alternate]).filter((c): c is RadioChannel => !!c && c.needsLicense)
  const licensedLabels = [...new Set(licensed.map((c) => c.label))]
  const conflicts = nets.filter((n) => n.check === 'conflict')
  const pageUrl = `${window.location.host}/plan/plans/${planId}/briefing`

  return frame(
    <>
      <div className="brief-bar" data-print-hide>
        <p className="m-0 text-[14.5px] text-muted">This is the page that prints, on A4. Choose Save as PDF in the print window to attach it to an announcement.</p>
        <button type="button" onClick={() => window.print()} className="brief-print-btn">
          <Printer size={16} aria-hidden /> Print or save as PDF
        </button>
      </div>

      <article className="brief-sheet" data-testid="brief-sheet">
        <header className="brief-head">
          <span className="brief-brand"><Mark /> BLUFOR Planning</span>
          <span className="brief-printed">Printed {printed}</span>
        </header>

        <h1 className="brief-title">{f.eventName}</h1>
        {where && <p className="brief-where">{where}</p>}
        <p className="brief-for">
          Briefing for {f.sideName} (BLUFOR){unit ? ` · ${unit}` : ''}
        </p>

        {leftOut > 0 && (
          <p className="brief-warn" data-print-hide data-testid="brief-left-out">
            {leftOut === 1 ? '1 section is' : `${leftOut} sections are`} for leaders only, so this sheet leaves {leftOut === 1 ? 'it' : 'them'} out. Read {leftOut === 1 ? 'it' : 'them'} in the briefing.
          </p>
        )}

        {list.length === 0 && <p className="brief-warn" data-testid="brief-empty">Your leaders have not published the briefing yet. Nothing prints until they do.</p>}

        {list.map((s) => (
          <section key={s.id} className="brief-section">
            <h2>{s.title}</h2>
            <Markdown source={s.bodyMarkdown} className="brief-body" />
            {s.attachments.length > 0 && (
              <p className="brief-files">Files in Planning: {s.attachments.map((a) => a.friendlyName).join(', ')}</p>
            )}
          </section>
        ))}

        {nets.length > 0 && (
          <section className="brief-section" data-testid="brief-comms">
            <h2>Comms</h2>
            <div className="brief-scroll">
            <table className="brief-table">
              <thead>
                <tr><th>Net</th><th>Channel</th><th>MHz</th><th>Alternate</th></tr>
              </thead>
              <tbody>
                {nets.map((n) => (
                  <tr key={n.id}>
                    <td>{n.name}</td>
                    <td>{n.primary.label}</td>
                    <td className="brief-mono">{mhz(n.primary)}</td>
                    <td>{n.alternate ? `${n.alternate.label} · ${mhz(n.alternate)}` : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </div>
            {conflicts.length > 0 && (
              <p className="brief-warn">Check before game day: {conflicts.map((n) => n.name).join(', ')} shares a channel with another net.</p>
            )}
            {licensedLabels.length > 0 && (
              <p className="brief-note">{licensedLabels.join(", ")} {licensedLabels.length === 1 ? "needs a license" : "need a license"}. Other channels listed need none.</p>
            )}
          </section>
        )}

        {unit && assignment && (
          <section className="brief-section">
            <h2>Your unit</h2>
            <p className="brief-body">{[assignment.platoon?.name, assignment.squad?.name].filter(Boolean).join(' › ')}. {assignment.callsign ? `${assignment.callsign} (you).` : ''}</p>
          </section>
        )}

        <footer className="brief-foot">
          <span>{pageUrl}</span>
          <span>In the field: BLUFOR Tracking › Event briefing, without signal.</span>
        </footer>
      </article>
    </>,
  )
}
