import { useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, File as FileIcon, Pencil, Printer } from 'lucide-react'
import { Card, Chip, Note } from '@/components/ui'
import { usePlan } from '@/hooks/usePlan'
import { ApiError, get, post, type BriefingAttachment, type BriefingSection } from '@/lib/api'
import { Markdown } from '@/lib/markdown'
import { cn } from '@/lib/utils'

/**
 * The Briefing as a player reads it: boards B02 (desktop) and B03 (phone), #1024.
 *
 * <b>Who sees what.</b> The API returns only the sections this reader may read: the published text,
 * and the leaders' annex only to a squad leader or above. This page draws what it is given and has no
 * second filter, so a hidden section cannot be uncovered by a bug here. (BriefingEditorTests pins it.)
 *
 * <b>"Changed".</b> A section counts as changed when it was published after the reader's last visit.
 * The marker is the WORD "changed" (and the date on a desktop), never a dot alone: a dot is colour
 * only, and it says nothing to a screen reader. With no earlier visit nothing is marked, because a
 * first read has no "before".
 *
 * <b>When the visit is recorded.</b> After the markers are drawn, once per opening of the page. A
 * reload then clears them, which is what "since your last visit" means. The record call is best effort:
 * if it fails the reader still has the briefing.
 *
 */

const day = (iso: string) => new Date(iso).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
const kb = (n: number) => (n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)
const slug = (id: string) => `briefing-${id}`

/** True when the section was published after the reader's last visit. No visit on record means false. */
function isChanged(s: BriefingSection, lastSeenAt: string | null | undefined): boolean {
  if (!lastSeenAt || !s.publishedAt) return false
  return new Date(s.publishedAt).getTime() > new Date(lastSeenAt).getTime()
}

export function BriefingPage() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const staff = plan.myRole === 'owner' || plan.myRole === 'coLeader'
  const base = `/plans/${planId}/info-sections`

  const sections = useQuery({ queryKey: ['briefing-read', planId], queryFn: () => get<BriefingSection[]>(`${base}?view=published`), enabled: !!planId })
  const visit = useQuery({
    queryKey: ['briefing-visit', planId],
    queryFn: () => get<{ lastSeenAt: string | null }>(`${base}/visit`),
    enabled: !!planId,
    // The moment must not move while the page is open, or the markers would vanish under the reader.
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  })

  // `?view=published`: the plain list gives STAFF their draft text and draft audience. This page is what
  // players read, so it asks for the published snapshot for every role (Planning #1189).
  const list = (sections.data ?? []).filter((s) => s.publishedAt !== null)
  const seen = visit.data?.lastSeenAt
  const changed = visit.isSuccess ? list.filter((s) => isChanged(s, seen)) : []

  // Record the visit once, after both answers are in and the markers are on screen.
  const recorded = useRef(false)
  useEffect(() => {
    if (recorded.current || !sections.isSuccess || !visit.isSuccess) return
    recorded.current = true
    post(`${base}/visit`).catch(() => undefined)
  }, [sections.isSuccess, visit.isSuccess, base])

  const firstChanged = changed[0]?.id ?? list[0]?.id
  const [open, setOpen] = useState<Record<string, boolean>>({})
  const isOpen = (id: string) => open[id] ?? id === firstChanged

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="briefing-reader">{inner}</main>

  if (sections.isError) {
    const refused = sections.error instanceof ApiError && sections.error.status === 404
    return frame(<Note tone="error">{refused ? 'You do not have a place on this side.' : 'The briefing could not be loaded.'}</Note>)
  }
  if (!sections.data) return frame(<div className="h-40" aria-busy="true" />)

  const updated = list.reduce<string | null>((m, s) => (s.publishedAt && (!m || s.publishedAt > m) ? s.publishedAt : m), null)
  const count = changed.length
  const sub = [
    plan.facts.sideName,
    updated && `updated ${day(updated)}`,
    count > 0 && `${count} ${count === 1 ? 'section' : 'sections'} changed since your last visit`,
  ].filter(Boolean).join(' · ')

  return frame(
    <>
      <div className="flex items-start justify-between gap-4">
        <div>
          <h1 className="text-[28px] font-bold leading-tight text-fg">Briefing</h1>
          <p className="mt-1 text-[14.5px] text-muted" data-testid="briefing-sub">{sub}</p>
        </div>
        <div className="flex shrink-0 flex-wrap gap-2" data-print-hide>
          {/* B04 (#1025, #1246): the A4 page was built but nothing led to it. */}
          {list.length > 0 && (
            <Link to={`/plans/${planId}/briefing/print`} className="inline-flex items-center gap-2 rounded-control border border-line px-3.5 py-2 text-[14px] font-semibold text-fg no-underline">
              <Printer size={16} aria-hidden /> Print
            </Link>
          )}
          {staff && (
            <Link to={`/plans/${planId}/briefing`} className="inline-flex items-center gap-2 rounded-control border border-line px-3.5 py-2 text-[14px] font-semibold text-fg no-underline">
              <Pencil size={16} aria-hidden /> Edit briefing
            </Link>
          )}
        </div>
      </div>

      {list.length === 0 ? (
        <Card className="mt-6 p-6 text-[14.5px] text-muted">Your leaders have not published the briefing yet.</Card>
      ) : (
        <div className="mt-6 md:grid md:grid-cols-[236px_1fr] md:gap-10">
          <nav aria-label="Contents" className="hidden md:block">
            <p className="text-[11.5px] font-bold uppercase tracking-wide text-muted">Contents</p>
            <ul className="mt-3 space-y-0.5">
              {list.map((s) => (
                <li key={s.id}>
                  <a href={`#${slug(s.id)}`} className="flex items-center justify-between gap-2 rounded-tag px-3 py-2 text-[14.5px] text-fg no-underline hover:bg-raised">
                    <span>{s.title}</span>
                    {isChanged(s, seen) && <span className="inline-flex items-center gap-1.5 text-[12.5px] font-semibold text-link"><span aria-hidden className="size-1.5 rounded-full bg-link" />changed</span>}
                  </a>
                </li>
              ))}
            </ul>
          </nav>

          <div className="space-y-3 md:space-y-10">
            {list.map((s) => (
              <SectionView key={s.id} s={s} base={base} changed={isChanged(s, seen)} open={isOpen(s.id)} onToggle={() => setOpen((o) => ({ ...o, [s.id]: !isOpen(s.id) }))} />
            ))}
          </div>
        </div>
      )}
    </>,
  )
}

function SectionView({ s, base, changed, open, onToggle }: { s: BriefingSection; base: string; changed: boolean; open: boolean; onToggle: () => void }) {
  const bodyId = `${slug(s.id)}-body`
  return (
    <section id={slug(s.id)} aria-labelledby={`${slug(s.id)}-h`} data-testid="briefing-section" data-changed={changed ? 'true' : 'false'}
      className="scroll-mt-20 rounded-card border border-line bg-panel md:rounded-none md:border-0 md:bg-transparent">
      {/* A phone folds each section; a desktop shows them all, so the button is drawn on a phone only. */}
      <h2 id={`${slug(s.id)}-h`} className="m-0 text-[17px] font-bold text-fg md:text-[24px]">
        <button type="button" onClick={onToggle} aria-expanded={open} aria-controls={bodyId}
          className="flex min-h-[52px] w-full items-center gap-2 px-4 text-left font-[inherit] md:pointer-events-none md:min-h-0 md:px-0">
          <span>{s.title}</span>
          {s.audience === 'leaders' && <Chip tone="amber">Leaders only</Chip>}
          {changed && <Chip tone="blue" className="ml-1">Changed<span className="hidden md:inline">&nbsp;{day(s.publishedAt!)}</span></Chip>}
          <ChevronDown size={18} aria-hidden className={cn('ml-auto text-muted transition-transform md:hidden', open && 'rotate-180')} />
        </button>
      </h2>
      <div id={bodyId} className={cn('px-4 pb-4 md:block md:px-0 md:pb-0 md:pt-3', !open && 'hidden')}>
        {s.bodyMarkdown.trim() ? <Markdown source={s.bodyMarkdown} /> : <p className="text-muted">This section has no text.</p>}
        {s.attachments.length > 0 && (
          <ul className="mt-4 space-y-2">
            {s.attachments.map((a) => <FileRow key={a.id} a={a} url={`${base}/${s.id}/attachments/${a.id}/download-url`} />)}
          </ul>
        )}
      </div>
    </section>
  )
}

function FileRow({ a, url }: { a: BriefingAttachment; url: string }) {
  const [failed, setFailed] = useState(false)
  async function openIt() {
    setFailed(false)
    try {
      const { downloadUrl } = await get<{ downloadUrl: string }>(url)
      window.open(downloadUrl, '_blank', 'noopener,noreferrer')
    } catch {
      setFailed(true)
    }
  }
  return (
    <li className="flex items-center gap-3 rounded-control border border-line bg-ink px-3.5 py-3 text-[14px] text-fg md:max-w-[360px]">
      <FileIcon size={18} className="shrink-0 text-muted" aria-hidden />
      <span className="min-w-0 flex-1 truncate">{a.friendlyName} · {kb(a.fileSizeBytes)}</span>
      <button type="button" onClick={openIt} aria-label={`Open ${a.friendlyName}`} className="font-semibold text-link">Open</button>
      {failed && <span role="alert" className="text-[12.5px] text-err">Could not open.</span>}
    </li>
  )
}
