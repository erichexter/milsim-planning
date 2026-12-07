import { Suspense, lazy } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ChevronLeft } from 'lucide-react'
import { buttonClass } from '@/components/buttonStyle'
import { get } from '@/lib/api'
import '@/vendor/map-editor/editor.css'

/* The editor is MapLibre and a thousand lines of Tracking's code, so it loads only when somebody
 * opens the map, not with the rest of Planning. */
const Editor = lazy(() => import('@/vendor/map-editor/Editor'))

/**
 * The map editor, board MP2 (#1028).
 *
 * The editor itself is Tracking web's, vendored under src/vendor/map-editor with a storage adapter
 * that saves to Planning (see api.ts there). This page is the frame around it: the title, "saves as
 * you go", Done, and the one thing Planning does differently from Tracking: a leader's own "Event map"
 * tile layer is saved and goes to Tracking, but Planning does not show it.
 */
export function MapEditorPage() {
  const { planId = '' } = useParams()
  const plan = useQuery({
    queryKey: ['plan', planId],
    queryFn: () => get<{ sideName: string; eventName: string }>(`/plans/${planId}`),
    enabled: !!planId,
  })

  return (
    <div className="flex h-[calc(100vh-56px)] flex-col" data-testid="map-editor">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3 md:px-6">
        <div className="flex min-w-0 items-center gap-2">
          <Link to="/plans" aria-label="Back to my plans" className="text-muted hover:text-fg">
            <ChevronLeft size={20} aria-hidden />
          </Link>
          <h1 className="m-0 truncate text-[17px] font-semibold">
            Map{plan.data ? ` · ${plan.data.sideName} · ${plan.data.eventName}` : ''}
          </h1>
        </div>
        <div className="flex items-center gap-4">
          <span className="hidden text-[13.5px] text-muted md:inline">Saves as you go</span>
          <Link to="/plans" className={buttonClass('primary')}>
            Done
          </Link>
        </div>
      </div>
      <p className="m-0 border-b border-line px-4 py-2 text-[13px] text-muted md:px-6" data-testid="event-map-note">
        Your own event map layer is saved and goes to BLUFOR Tracking with the side. Planning does not show it here; Tracking does.
      </p>
      <div className="vme min-h-0 flex-1">
        <Suspense fallback={<div className="h-full" aria-busy="true" />}>
          <Editor />
        </Suspense>
      </div>
    </div>
  )
}
