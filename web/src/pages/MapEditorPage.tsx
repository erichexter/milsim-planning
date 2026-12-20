import { Suspense, lazy, useState } from 'react'
import { Link, useParams } from 'react-router'
import { ChevronLeft, WifiOff } from 'lucide-react'
import { buttonClass } from '@/components/buttonStyle'
import { usePlan } from '@/hooks/usePlan'
import { useOnline } from '@/hooks/useOnline'
import '@/vendor/map-editor/editor.css'
import type maplibregl from '@/vendor/map-editor/maplibre'
import { planningTransformRequest } from '@/lib/trace'

/* The editor is MapLibre and a thousand lines of Tracking's code, so it loads only when somebody
 * opens the map, not with the rest of Planning. */
const Editor = lazy(() => import('@/vendor/map-editor/Editor'))
/* The trace layer panel draws on the map, so it loads with the editor, not with Planning. */
const TracePanel = lazy(() => import('@/components/TracePanel'))

/**
 * The map editor, board MP2 (#1028).
 *
 * The editor itself is Tracking web's, vendored under src/vendor/map-editor with a storage adapter
 * that saves to Planning (see api.ts there). This page is the frame around it: the title, "saves as
 * you go", Done, and the one thing Planning does differently from Tracking: a leader's own "Event map"
 * tile layer is saved and goes to Tracking, but Planning does not show it.
 *
 * It is a staff-only child of the plan workspace (routes.tsx), so the plan's names come from the
 * workspace's overview and a unit leader gets the E03 card instead.
 */
export function MapEditorPage() {
  const { planId = '' } = useParams()
  const { facts } = usePlan()
  // The editor hands its map over, so the trace layer (#1029) can draw on it.
  const [map, setMap] = useState<maplibregl.Map | null>(null)
  const online = useOnline()

  return (
    <div className="flex h-[calc(100vh-56px)] flex-col" data-testid="map-editor">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3 md:px-6">
        <div className="flex min-w-0 items-center gap-2">
          <Link to={`/plans/${planId}/map`} aria-label="Back to the map" className="text-muted hover:text-fg">
            <ChevronLeft size={20} aria-hidden />
          </Link>
          <h1 className="m-0 truncate text-[17px] font-semibold">
            Map · {facts.sideName} · {facts.eventName}
          </h1>
        </div>
        <div className="flex items-center gap-4">
          {online ? (
            <span className="hidden text-[13.5px] text-muted md:inline">Saves as you go</span>
          ) : (
            <span className="text-[13.5px] text-warn" data-testid="map-paused-state">Paused · offline</span>
          )}
          <Link to={`/plans/${planId}/map`} className={buttonClass('primary')}>
            Done
          </Link>
        </div>
      </div>
      <p className="m-0 border-b border-line px-4 py-2 text-[13px] text-muted md:px-6" data-testid="event-map-note">
        Your own event map layer is saved and goes to BLUFOR Tracking with the side. Planning does not show it here; Tracking does.
      </p>
      {!online && (
        <div role="status" data-testid="map-paused" className="flex items-center gap-3 border-b border-warn-line bg-warn-bg px-4 py-2.5 text-[14px] text-fg md:px-6">
          <WifiOff size={18} aria-hidden className="shrink-0 text-warn" />
          <span>Map editing is paused while you are offline. Everything you saved is safe. A shape you were drawing is kept on this device, even if you leave this page. Reconnect to carry on.</span>
        </div>
      )}
      {/* While offline the editor is inert: no clicks, keys or focus reach it, so nothing starts a save
       * that cannot finish. It stays mounted, so a boundary, route or zone half drawn is still there when
       * the network returns. The editor clears a shape before it saves it, so a save that fails midway
       * would lose it; pausing first is what keeps "nothing lost" true. */}
      <div className={`vme min-h-0 flex-1 ${online ? '' : 'opacity-60'}`} inert={!online} data-testid="map-editor-body">
        <Suspense fallback={<div className="h-full" aria-busy="true" />}>
          <Editor planningPanel={<Suspense fallback={null}><TracePanel planId={planId} map={map} /></Suspense>} onMap={setMap} transformRequest={planningTransformRequest} />
        </Suspense>
      </div>
    </div>
  )
}
