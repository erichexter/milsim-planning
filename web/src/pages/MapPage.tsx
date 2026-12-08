import { useRef, useState, type DragEvent, type FormEvent, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Check, Eye, File, Image, Layers, Link as LinkIcon, Map as MapIcon, Pencil, Upload } from 'lucide-react'
import { buttonClass } from '@/components/buttonStyle'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { usePlan } from '@/hooks/usePlan'
import { ApiError, NetworkError, api, del, get, post, put } from '@/lib/api'
import {
  baseLayerLine,
  featuresLine,
  gridLine,
  packLine,
  preview,
  resourceLine,
  uploadType,
  type MapResource,
  type MapSummary,
} from '@/lib/mapPack'
import { cn } from '@/lib/utils'

const MAX_UPLOAD = 10 * 1024 * 1024

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

/**
 * Map, board MP1 (#1027). The side's map at a glance: the AO over Satellite, what goes to Tracking
 * (base layer and its tile test, the offline pack, points and zones, grid), and the files and links
 * for the side. The drawing happens in the map editor (MP2, #1028).
 *
 * Without an AO the card is X02's empty state, because Tracking needs the AO and the offline pack is
 * cut from it.
 */
export function MapPage() {
  const { planId = '' } = useParams()
  const { facts } = usePlan()
  const short = facts.shortName
  const qc = useQueryClient()
  const summary = useQuery({ queryKey: ['map-summary', planId], queryFn: () => get<MapSummary>(`/plans/${planId}/map/summary`) })
  const ao = useQuery({
    queryKey: ['ao-config', planId],
    queryFn: () => get<{ boundary: { coordinates: [number, number][][] } | null }>(`/plans/${planId}/map/ao-config`),
  })

  return (
    <main data-testid="map-page" className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <div className="flex items-start justify-between gap-4">
        <h1 className="m-0 text-[28px] font-bold">Map</h1>
        {/* MP3 (#1030, #1246): staff check what a player sees. */}
        <Link to={`/plans/${planId}/map/player`} className="inline-flex items-center gap-2 rounded-lg border border-line px-3.5 py-2 text-[14px] font-semibold text-fg no-underline">
          <Eye size={16} aria-hidden /> Player view
        </Link>
      </div>
      <p className="mb-0 mt-2 text-[15px] text-muted">
        {short}'s map goes to {short}'s game in BLUFOR Tracking. Players download it there for the field.
      </p>

      {summary.isError && (
        <Note tone="error" className="mt-6">
          {errorText(summary.error, 'The map could not be loaded.')}
        </Note>
      )}
      {summary.data && !summary.data.hasAo && <NoAo planId={planId} />}
      {summary.data && summary.data.hasAo && (
        <SideMap
          planId={planId}
          short={short}
          s={summary.data}
          ring={ao.data?.boundary?.coordinates[0] ?? null}
          onChange={(next) => qc.setQueryData(['map-summary', planId], next)}
        />
      )}

      <FilesAndLinks planId={planId} short={short} />
    </main>
  )
}

/** X02: "No AO yet". */
function NoAo({ planId }: { planId: string }) {
  return (
    <Card className="mt-6 max-w-[432px] p-6" data-testid="no-ao">
      <div className="flex h-[52px] w-[52px] items-center justify-center rounded-[12px] bg-raised text-muted">
        <MapIcon size={26} aria-hidden />
      </div>
      <h2 className="mb-0 mt-5 text-[18px] font-bold">No AO yet</h2>
      <p className="mb-0 mt-2 text-[14px] leading-relaxed text-muted">
        Draw the play area first. Tracking needs it, and it sets the offline map for players.
      </p>
      <Link to={`/plans/${planId}/map/edit`} className={buttonClass('primary', 'mt-5')}>
        Draw the AO
      </Link>
    </Card>
  )
}

function SideMap({ planId, short, s, ring, onChange }: { planId: string; short: string; s: MapSummary; ring: [number, number][] | null; onChange: (s: MapSummary) => void }) {
  const [maxZoom, setMaxZoom] = useState(s.maxZoom)
  const [busy, setBusy] = useState<'range' | 'test' | null>(null)
  const [error, setError] = useState<string | null>(null)

  async function run(kind: 'range' | 'test') {
    setBusy(kind)
    setError(null)
    try {
      const next =
        kind === 'range'
          ? await put<MapSummary>(`/plans/${planId}/map/pack-range`, { minZoom: s.minZoom, maxZoom })
          : await post<MapSummary>(`/plans/${planId}/map/tile-test`)
      onChange(next)
      setMaxZoom(next.maxZoom)
    } catch (err) {
      setError(errorText(err, 'That did not save. Try again.'))
    } finally {
      setBusy(null)
    }
  }

  const testFailed = s.tileTest ? !s.tileTest.passed : false
  const rows: { title: string; line: string; ok: boolean; extra?: ReactNode }[] = [
    { title: 'AO boundary', line: `Drawn · ${s.areaKm2.toFixed(1)} km²`, ok: true },
    {
      title: 'Base layer',
      line: baseLayerLine(s),
      ok: !!s.tileTest?.passed,
      extra: (
        <button type="button" className="mt-1 text-[13px] font-semibold text-link" disabled={busy !== null} onClick={() => run('test')}>
          {busy === 'test' ? 'Testing…' : s.tileTest ? 'Test again' : 'Test now'}
        </button>
      ),
    },
    {
      title: 'Zoom range',
      line: packLine(s),
      ok: !!s.pack && !s.pack.warn && !s.pack.topZoomDropped,
      extra: (
        <ZoomSlider
          s={s}
          value={maxZoom}
          onValue={setMaxZoom}
          saving={busy === 'range'}
          onSave={() => run('range')}
        />
      ),
    },
    { title: 'Points and zones', line: featuresLine(s), ok: true },
    { title: 'Grid', line: gridLine(s.gridMode), ok: true },
  ]

  return (
    <Card className="mt-6 p-6" data-testid="side-map">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="m-0 text-[17px] font-bold">{short}'s map</h2>
          <Chip tone="green">Goes to {short}'s game</Chip>
        </div>
        <Link to={`/plans/${planId}/map/edit`} className={buttonClass('primary')}>
          <Pencil size={16} aria-hidden /> Open map editor
        </Link>
      </div>
      <div className="mt-5 grid gap-6 lg:grid-cols-[minmax(0,560px)_1fr]">
        <AoPreview ring={ring} />
        <ul className="m-0 list-none p-0" data-testid="map-checklist">
          {rows.map((r, i) => (
            <li key={r.title} className={cn('flex gap-3 py-3', i < rows.length - 1 && 'border-b border-line')}>
              {r.ok ? (
                <Check size={18} className="mt-0.5 shrink-0 text-ok" aria-label="Done" />
              ) : (
                <AlertTriangle size={18} className="mt-0.5 shrink-0 text-warn" aria-label="Needs a look" />
              )}
              <div className="min-w-0">
                <div className="text-[14.5px] font-semibold">{r.title}</div>
                <div className={cn('mt-0.5 text-[13px] leading-snug', r.title === 'Base layer' && testFailed ? 'text-err' : 'text-muted')} data-testid={`row-${r.title}`}>
                  {r.line}
                </div>
                {r.extra}
              </div>
            </li>
          ))}
        </ul>
      </div>
      {s.pack?.topZoomDropped && (
        <Note tone="warn" className="mt-4">
          The pack is over 40,000 tiles, so Tracking stops at zoom {s.pack.effectiveMaxZoom}. Draw a smaller AO or lower the highest zoom.
        </Note>
      )}
      {s.pack?.warn && !s.pack.topZoomDropped && (
        <Note tone="warn" className="mt-4">
          The pack is over 12,000 tiles. Tracking asks each player to confirm the download. A lower highest zoom makes it smaller.
        </Note>
      )}
      {error && (
        <Note tone="error" className="mt-4">
          {error}
        </Note>
      )}
    </Card>
  )
}

/** The highest zoom in the pack: 13–16 on Satellite, to 18 on the leader's own event map. Saving runs the tile test. */
function ZoomSlider({ s, value, onValue, saving, onSave }: { s: MapSummary; value: number; onValue: (n: number) => void; saving: boolean; onSave: () => void }) {
  if (s.maxZoomAllowed <= s.minZoom) return null
  return (
    <div className="mt-2 flex flex-wrap items-center gap-3">
      <label htmlFor="max-zoom" className="text-[13px] text-muted">
        Highest zoom
      </label>
      <input
        id="max-zoom"
        type="range"
        min={s.minZoom}
        max={s.maxZoomAllowed}
        step={1}
        value={value}
        onChange={(e) => onValue(Number(e.target.value))}
        className="w-36 accent-button"
      />
      <span className="w-6 text-[13px] font-semibold tabular-nums">{value}</span>
      {value !== s.maxZoom && (
        <Button type="button" variant="ghost" className="h-8 px-3 text-[13px]" disabled={saving} onClick={onSave}>
          {saving ? 'Saving…' : 'Save and test'}
        </Button>
      )}
    </div>
  )
}

/** The AO over Satellite tiles, drawn as one SVG so it scales. Tiles come from tiles.hexception.com, the one map host the page allows. */
function AoPreview({ ring }: { ring: [number, number][] | null }) {
  const W = 560, H = 342
  const p = ring ? preview(ring, W, H) : null
  return (
    <div className="self-start overflow-hidden rounded-[10px] border border-line bg-raised" data-testid="ao-preview">
      <svg viewBox={`0 0 ${W} ${H}`} className="block h-auto w-full" role="img" aria-label="The AO over satellite imagery">
        {p?.tiles.map((t) => <image key={t.key} href={t.href} x={t.x} y={t.y} width={256} height={256} />)}
        {p && <polygon points={p.ring} fill="rgba(250, 204, 21, 0.08)" stroke="#FACC15" strokeWidth={3} strokeLinejoin="round" />}
      </svg>
    </div>
  )
}

function FilesAndLinks({ planId, short }: { planId: string; short: string }) {
  const qc = useQueryClient()
  const key = ['map-resources', planId]
  const list = useQuery({ queryKey: key, queryFn: () => get<MapResource[]>(`/plans/${planId}/map-resources`) })
  const [adding, setAdding] = useState(false)
  const [name, setName] = useState('')
  const [url, setUrl] = useState('')
  const [leadersOnly, setLeadersOnly] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [uploading, setUploading] = useState<string | null>(null)
  const [over, setOver] = useState(false)
  const picker = useRef<HTMLInputElement>(null)
  const refresh = () => qc.invalidateQueries({ queryKey: key })

  async function addLink(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      await post(`/plans/${planId}/map-resources/external`, { externalUrl: url.trim(), friendlyName: name.trim() || null, leadersOnly })
      setAdding(false)
      setName('')
      setUrl('')
      setLeadersOnly(false)
      await refresh()
    } catch (err) {
      setError(errorText(err, 'The link did not save. Try again.'))
    }
  }

  async function upload(files: FileList | null) {
    if (!files || files.length === 0) return
    setError(null)
    for (const file of Array.from(files)) {
      const type = uploadType(file)
      if (!type) {
        setError(`${file.name} is not a PDF, PNG, JPG, GIF, KML, KMZ or ZIP file.`)
        continue
      }
      if (file.size > MAX_UPLOAD) {
        setError(`${file.name} is over 10 MB.`)
        continue
      }
      setUploading(file.name)
      try {
        const id = crypto.randomUUID()
        const slot = await post<{ presignedPutUrl: string; r2Key: string }>(`/plans/${planId}/map-resources/${id}/upload-url`, {
          fileName: file.name,
          contentType: type,
          fileSizeBytes: file.size,
          friendlyName: file.name,
        })
        await api(slot.presignedPutUrl.replace(/^.*?\/api\//, ''), { method: 'PUT', body: file, headers: { 'Content-Type': type } })
        await post(`/plans/${planId}/map-resources/${id}/confirm`, { r2Key: slot.r2Key, contentType: type, fileSizeBytes: file.size })
      } catch (err) {
        setError(errorText(err, `${file.name} did not upload. Try again.`))
      }
    }
    setUploading(null)
    await refresh()
  }

  async function remove(r: MapResource) {
    setError(null)
    try {
      await del(`/plans/${planId}/map-resources/${r.id}`)
      await refresh()
    } catch (err) {
      setError(errorText(err, 'That did not remove. Try again.'))
    }
  }

  /* A new upload goes to the whole side, and the leader marks it here. The server never widens a
   * replaced file on its own (MapResourceService), so this button is the only way back to everyone. */
  async function setAudience(r: MapResource, leaders: boolean) {
    setError(null)
    try {
      await put(`/plans/${planId}/map-resources/${r.id}/audience`, { leadersOnly: leaders })
      await refresh()
    } catch (err) {
      setError(errorText(err, 'That did not save. Try again.'))
    }
  }

  function drop(e: DragEvent) {
    e.preventDefault()
    setOver(false)
    void upload(e.dataTransfer.files)
  }

  const items = list.data ?? []
  return (
    <section className="mt-8" data-testid="map-files">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="m-0 text-[17px] font-bold">Files and links for {short}</h2>
        <Button type="button" variant="ghost" onClick={() => setAdding((a) => !a)}>
          <LinkIcon size={16} aria-hidden /> Add link
        </Button>
      </div>

      {/* MP1's per-file audience (M7, #1248, Q24). "Leaders only" is the player map's line: squad leaders and up. */}
      <p className="m-0 mt-1 text-[13.5px] text-muted" data-testid="files-audience">
        Every player on {short} can see and open each file and link here, unless you mark it leaders only. Leaders only means squad leaders and up.
      </p>

      {adding && (
        <Card className="mt-3 p-4">
          <form onSubmit={addLink} className="grid gap-3 md:grid-cols-[1fr_1.5fr_auto] md:items-end">
            <Field label="Name" htmlFor="link-name">
              <Input id="link-name" value={name} onChange={(e) => setName(e.target.value)} placeholder="CalTopo team map" maxLength={200} />
            </Field>
            <Field label="Web address" htmlFor="link-url" required>
              <Input id="link-url" value={url} onChange={(e) => setUrl(e.target.value)} placeholder="https://" required />
            </Field>
            <Button type="submit" disabled={!url.trim()}>
              Save link
            </Button>
            <label className="flex items-center gap-2 text-[14px] md:col-span-3">
              <input type="checkbox" checked={leadersOnly} onChange={(e) => setLeadersOnly(e.target.checked)} />
              Leaders only (squad leaders and up)
            </label>
          </form>
        </Card>
      )}

      <div className="mt-3 grid gap-4 lg:grid-cols-[minmax(0,1fr)_336px]">
        <ul className="m-0 flex list-none flex-col gap-2.5 p-0">
          {list.isSuccess && items.length === 0 && (
            <li className="text-[14px] text-muted">No files or links yet. A printed field map or a CalTopo link helps players before the event.</li>
          )}
          {items.map((r) => {
            const Icon = !r.isFile ? LinkIcon : r.contentType?.startsWith('image/') ? Image : r.contentType?.includes('google-earth') ? Layers : File
            return (
              <li key={r.id}>
                <Card className="flex items-center gap-4 px-4 py-2.5">
                  <Icon size={20} className="shrink-0 text-muted" aria-hidden />
                  <div className="min-w-0 flex-1">
                    <div className="truncate text-[14.5px] font-semibold">
                      {r.isFile ? r.friendlyName : (
                        <a href={r.externalUrl ?? undefined} target="_blank" rel="noopener noreferrer" className="text-fg">
                          {r.friendlyName || r.externalUrl}
                        </a>
                      )}
                    </div>
                    <div className="text-[12.5px] text-muted">{resourceLine(r)}</div>
                  </div>
                  {r.leadersOnly && <Chip tone="amber">Leaders only</Chip>}
                  <button type="button" className="text-[14px] font-semibold text-link" onClick={() => void setAudience(r, !r.leadersOnly)}>
                    {r.leadersOnly ? 'Show to everyone' : 'Make leaders only'}
                  </button>
                  <button type="button" className="text-[14px] font-semibold text-err" onClick={() => remove(r)}>
                    Remove
                  </button>
                </Card>
              </li>
            )
          })}
        </ul>
        <div
          role="button"
          tabIndex={0}
          aria-label="Add files"
          onClick={() => picker.current?.click()}
          onKeyDown={(e) => (e.key === 'Enter' || e.key === ' ') && picker.current?.click()}
          onDragOver={(e) => {
            e.preventDefault()
            setOver(true)
          }}
          onDragLeave={() => setOver(false)}
          onDrop={drop}
          className={cn(
            'flex min-h-[180px] cursor-pointer flex-col items-center justify-center gap-2 rounded-[12px] border-2 border-dashed p-6 text-center',
            over ? 'border-link bg-info-bg' : 'border-line',
          )}
          data-testid="dropzone"
        >
          <Upload size={22} className="text-muted" aria-hidden />
          <div className="text-[15px] font-semibold">{uploading ? `Uploading ${uploading}…` : 'Drop files to add'}</div>
          <div className="text-[13px] text-muted">PDF, PNG, JPG, KMZ · up to 10 MB</div>
          <input
            ref={picker}
            type="file"
            multiple
            hidden
            accept=".pdf,.png,.jpg,.jpeg,.gif,.kml,.kmz,.zip"
            data-testid="file-input"
            onChange={(e) => {
              void upload(e.target.files)
              e.target.value = ''
            }}
          />
        </div>
      </div>
      {error && (
        <Note tone="error" className="mt-3">
          {error}
        </Note>
      )}
      <Note tone="info" className="mt-4">
        Everyone on {short} can open these files and links in Planning, to read and print before the event.
      </Note>
    </section>
  )
}
