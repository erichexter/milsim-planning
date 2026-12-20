import { Suspense, lazy, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, Download, FileText, Image as ImageIcon, Layers, Link as LinkIcon, Map as MapIcon } from 'lucide-react'
import { Card, Note } from '@/components/ui'
import { buttonClass } from '@/components/buttonStyle'
import { TRACKING_URL } from '@/components/AppShell'
import { usePlan } from '@/hooks/usePlan'
import { API_BASE, get } from '@/lib/api'
import { readSession } from '@/lib/session'
import { fileKind, isInAppBrowser, type MapFile, type PlayerMapView } from '@/lib/playerMap'

/* MapLibre is large, so it loads only when somebody opens the map, as on the editor page. */
const PlayerMapCanvas = lazy(() => import('@/components/PlayerMapCanvas'))

/**
 * The player map view, board MP3 (#1030).
 *
 * A player sees the AO, the grid and only the points and zones meant for them: the API filters by
 * audience (PlayerMapService), so nothing here hides anything. Below the map: where the map lives in
 * the field (Tracking, once the faction leader sends the side), and the side's map files.
 *
 * The names come from the workspace's overview, so the copy reads "Raven opens there when BARON
 * sends it", as the board does.
 */
export function PlayerMapPage() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const { facts } = plan
  const owner = plan.leaders.find((l) => l.roleLabel === 'Faction leader')
  const ownerName = owner?.callsign ?? owner?.name.split(/\s+/)[0] ?? 'the faction leader'

  const map = useQuery({ queryKey: ['player-map', planId], queryFn: () => get<PlayerMapView>(`/plans/${planId}/map/player`), enabled: !!planId })
  const files = useQuery({ queryKey: ['map-resources', planId], queryFn: () => get<MapFile[]>(`/plans/${planId}/map-resources`), enabled: !!planId })
  const inApp = isInAppBrowser(navigator.userAgent)
  const sent = facts.status === 'InTracking'

  return (
    <main className="mx-auto w-full max-w-[880px] px-4 pb-16 pt-4 md:px-6 md:pt-8" data-testid="player-map">
      <div className="flex items-center gap-2">
        <Link to={`/plans/${planId}`} aria-label="Back to the plan" className="text-muted hover:text-fg">
          <ChevronLeft size={20} aria-hidden />
        </Link>
        <div className="min-w-0">
          <h1 className="m-0 text-[20px] font-bold leading-tight">Map</h1>
          <div className="truncate text-[13px] text-muted">
            {facts.shortName} · {facts.eventName}
          </div>
        </div>
      </div>

      <Card className="mt-4 h-[240px] overflow-hidden md:h-[420px]">
        {map.isError ? (
          <Note tone="error" className="m-4">The map could not be loaded.</Note>
        ) : map.data ? (
          <Suspense fallback={<div className="h-full" aria-busy="true" />}>
            <PlayerMapCanvas view={map.data} />
          </Suspense>
        ) : (
          <div className="h-full" aria-busy="true" aria-label="Loading the map" />
        )}
      </Card>
      {map.data && !map.data.boundary && (
        <p className="mt-2 text-[13.5px] text-muted" data-testid="no-ao">{ownerName} has not drawn the area of play yet.</p>
      )}

      <Card className="mt-4 border-ok bg-ok-bg p-4" data-testid="tracking-card">
        <div className="flex gap-3">
          <div className="grid h-10 w-10 shrink-0 place-items-center rounded-control bg-bg text-ok">
            <MapIcon size={20} aria-hidden />
          </div>
          <div>
            <div className="text-[16px] font-bold">In the field: BLUFOR Tracking</div>
            <p className="m-0 mt-1 text-[14px]">
              {sent
                ? `${facts.shortName} is in Tracking now. Sign in with this account and download the map before you drive out.`
                : `${facts.shortName} opens there when ${ownerName} sends it, and we email you. Sign in with this account and download the map before you drive out.`}
            </p>
          </div>
        </div>
        <a href={TRACKING_URL} className={buttonClass('primary', 'mt-3 w-full')}>
          <Download size={16} aria-hidden /> Get BLUFOR Tracking
        </a>
      </Card>

      <h2 className="mb-1 mt-6 text-[12px] font-bold uppercase tracking-wide text-muted">Files from {facts.shortName}'s leaders</h2>
      <FileList planId={planId} files={files.data} failed={files.isError} />
      {files.data && files.data.length > 0 && (
        <p className="mt-3 text-[13px] text-muted" data-testid="files-note">
          {/* No "also open offline in Tracking" line: the send never reads map files (M7, #1248). */}
          {inApp ? 'In Facebook’s browser, tap ⋯ › Open in Safari or Chrome to save one.' : 'Tap a file to save it to this device.'}
        </p>
      )}
    </main>
  )
}

function FileList({ planId, files, failed }: { planId: string; files?: MapFile[]; failed: boolean }) {
  const [error, setError] = useState<string | null>(null)
  if (failed) return <Note tone="error">The files could not be loaded.</Note>
  if (!files) return <div className="h-16" aria-busy="true" />
  if (files.length === 0) return <p className="m-0 text-[14px] text-muted">No map files yet.</p>

  /* A file needs the session's token, so it is fetched and handed to the browser as a download,
   * as the radio page does for its CHIRP file. An in-app browser drops this, hence the note above. */
  async function save(f: MapFile) {
    setError(null)
    try {
      const res = await fetch(`${API_BASE}/plans/${planId}/map-resources/${f.id}/file`, {
        credentials: 'omit',
        headers: { Authorization: `Bearer ${readSession()?.token ?? ''}` },
      })
      if (!res.ok) throw new Error()
      const url = URL.createObjectURL(await res.blob())
      const a = document.createElement('a')
      a.href = url
      a.download = f.friendlyName ?? 'map'
      a.click()
      URL.revokeObjectURL(url)
    } catch {
      setError(`${f.friendlyName ?? 'The file'} did not download. Try again.`)
    }
  }

  return (
    <>
      <ul className="m-0 list-none p-0" data-testid="map-files">
        {files.map((f) => {
          const kind = fileKind(f)
          const Icon = !f.isFile ? LinkIcon : kind === 'PDF' ? FileText : kind.includes('Google Earth') ? Layers : ImageIcon
          const body = (
            <>
              <Icon size={20} aria-hidden className="shrink-0 text-muted" />
              <span className="min-w-0 flex-1">
                <span className="block truncate text-[15px] font-semibold">{f.friendlyName ?? 'Map'}</span>
                <span className="block text-[13px] text-muted">{f.leadersOnly ? `${kind} · Leaders only` : kind}</span>
              </span>
              <ChevronRight size={18} aria-hidden className="text-muted" />
            </>
          )
          const row = 'flex w-full items-center gap-3 border-b border-line py-3 text-left text-fg no-underline'
          return (
            <li key={f.id}>
              {f.isFile ? (
                <button type="button" className={row} onClick={() => void save(f)}>{body}</button>
              ) : (
                <a href={f.externalUrl ?? '#'} target="_blank" rel="noopener noreferrer" className={row}>{body}</a>
              )}
            </li>
          )
        })}
      </ul>
      {error && <Note tone="error" className="mt-3">{error}</Note>}
    </>
  )
}
