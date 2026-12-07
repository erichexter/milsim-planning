import { useEffect, useRef, useState, type ChangeEvent, type MouseEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import maplibregl from '@/vendor/map-editor/maplibre'
import { API_BASE, ApiError, NetworkError, api, del, get, put } from '@/lib/api'
import { readSession } from '@/lib/session'
import type { TraceLayer } from '@/lib/trace'

/** A numbered pin, on the field map and on Satellite alike. */
const PIN = 'grid h-[22px] w-[22px] place-items-center rounded-full border-2 border-white bg-[#ffd23d] text-[12px] font-bold text-black shadow'

type Pending = { image: { x: number; y: number }[]; map: { lat: number; lng: number }[] }

const SRC = 'trace', LAYER = 'trace-raster', OUTLINE = 'trace-outline'
/** The trace sits UNDER the AO shade and the features, so the leader traces over it. */
const BELOW = ['ao-outside-fill', 'zones-fill', 'ao-boundary-line', 'ao-grid-line']

function message(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

/**
 * The trace layer panel in the map editor, board MP2 (#1029, review 2 M9): the event's own field
 * map under the AO, so the leader can draw the AO from it.
 *
 * Upload a PDF (page 1) or a picture; the server converts it. Then three pins: a spot on the field
 * map, then the same spot on Satellite, three times. The server fits the map to the pins and cuts
 * tiles, which the map draws from Planning itself. It is Planning only: the "Not sent" chip says so,
 * and nothing about it is in what Send to Tracking copies.
 */
export default function TracePanel({ planId, map }: { planId: string; map: maplibregl.Map | null }) {
  const qc = useQueryClient()
  const key = ['trace', planId]
  const { data: layer } = useQuery({
    queryKey: key,
    queryFn: () => get<TraceLayer | undefined>(`/plans/${planId}/map/trace`).then((t) => t ?? null),
    enabled: !!planId,
    refetchInterval: (q) => (q.state.data && ['converting', 'tiling'].includes(q.state.data.status) ? 1500 : false),
  })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [pending, setPending] = useState<Pending | null>(null)
  const [opacity, setOpacity] = useState(50)
  const [imageUrl, setImageUrl] = useState<string | null>(null)
  const fileInput = useRef<HTMLInputElement>(null)
  const set = (t: TraceLayer | null) => qc.setQueryData(key, t)

  useEffect(() => { if (layer) setOpacity(layer.opacityPct) }, [layer?.id, layer?.version]) // eslint-disable-line react-hooks/exhaustive-deps

  // The page picture, for the pins. It needs the session, so it is fetched and shown as a blob.
  const hasImage = !!layer && layer.imageWidth > 0
  useEffect(() => {
    if (!hasImage || !pending) return
    let url: string | null = null
    let live = true
    fetch(`${API_BASE}/plans/${planId}/map/trace/image`, { credentials: 'omit', headers: { Authorization: `Bearer ${readSession()?.token ?? ''}` } })
      .then((r) => (r.ok ? r.blob() : Promise.reject(new Error())))
      .then((b) => { if (live) { url = URL.createObjectURL(b); setImageUrl(url) } })
      .catch(() => live && setError('The field map did not load. Try again.'))
    return () => { live = false; if (url) URL.revokeObjectURL(url); setImageUrl(null) }
  }, [hasImage, !!pending, planId, layer?.version]) // eslint-disable-line react-hooks/exhaustive-deps

  // The tiles and the dashed outline on the map. Re-added after a base layer swap wipes them.
  useEffect(() => {
    if (!map) return
    const ready = layer?.status === 'ready' && layer.corners
    let label: maplibregl.Marker | null = null
    const draw = () => {
      if (!map.isStyleLoaded()) return
      for (const id of [LAYER, OUTLINE]) if (map.getLayer(id)) map.removeLayer(id)
      for (const id of [SRC, OUTLINE]) if (map.getSource(id)) map.removeSource(id)
      if (!ready || !layer.corners) return
      const lons = layer.corners.map((c) => c[0]), lats = layer.corners.map((c) => c[1])
      const before = BELOW.find((id) => map.getLayer(id))
      map.addSource(SRC, {
        type: 'raster',
        tiles: [`${window.location.origin}${API_BASE}/plans/${planId}/map/trace/tiles/{z}/{x}/{y}.png?v=${layer.version}`],
        tileSize: 256, minzoom: layer.minZoom, maxzoom: layer.maxZoom,
        bounds: [Math.min(...lons), Math.min(...lats), Math.max(...lons), Math.max(...lats)],
      })
      map.addLayer({ id: LAYER, type: 'raster', source: SRC, paint: { 'raster-opacity': opacity / 100 } }, before)
      map.addSource(OUTLINE, { type: 'geojson', data: { type: 'Feature', properties: {}, geometry: { type: 'Polygon', coordinates: [[...layer.corners, layer.corners[0]]] } } })
      map.addLayer({ id: OUTLINE, type: 'line', source: OUTLINE, paint: { 'line-color': '#ffffff', 'line-width': 2, 'line-dasharray': [3, 2] } }, before)
    }
    draw()
    map.on('styledata', draw)
    /* Zoomed out past the layer (a new plan opens on all of Texas), the leader would see nothing
     * after pinning. Go to the field map then; leave the view alone when they are already close. */
    if (ready && layer.corners && map.getZoom() < layer.minZoom) {
      const lons = layer.corners.map((c) => c[0]), lats = layer.corners.map((c) => c[1])
      map.fitBounds([[Math.min(...lons), Math.min(...lats)], [Math.max(...lons), Math.max(...lats)]], { padding: 40, animate: false })
    }
    if (ready && layer.corners) {
      const tag = document.createElement('div')
      tag.className = 'pointer-events-none whitespace-nowrap px-1.5 py-1 text-[12px] font-semibold text-white drop-shadow-[0_1px_2px_rgba(0,0,0,0.9)]'
      tag.setAttribute('data-testid', 'trace-tag')
      tag.textContent = `${layer.fileName} · ${opacity}% · Planning only`
      label = new maplibregl.Marker({ element: tag, anchor: 'top-left' }).setLngLat(layer.corners[0]).addTo(map)
    }
    return () => { map.off('styledata', draw); label?.remove() }
  }, [map, layer?.status, layer?.version, layer?.corners, planId]) // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (map?.getLayer(LAYER)) map.setPaintProperty(LAYER, 'raster-opacity', opacity / 100)
    const tag = document.querySelector('[data-testid="trace-tag"]')
    if (tag && layer) tag.textContent = `${layer.fileName} · ${opacity}% · Planning only`
  }, [map, opacity, layer])

  // While pinning, the next map click is the Satellite half of the pin pair.
  useEffect(() => {
    if (!map || !pending || pending.image.length !== pending.map.length + 1) return
    map.getCanvas().style.cursor = 'crosshair'
    const onClick = (e: maplibregl.MapMouseEvent) => setPending((p) => (p ? { ...p, map: [...p.map, { lat: e.lngLat.lat, lng: e.lngLat.lng }] } : p))
    map.once('click', onClick)
    return () => { map.off('click', onClick); map.getCanvas().style.cursor = '' }
  }, [map, pending])

  // Numbered pins on Satellite while placing them.
  useEffect(() => {
    if (!map || !pending) return
    const ms = pending.map.map((p, i) => {
      const el = document.createElement('div')
      el.className = PIN
      el.textContent = String(i + 1)
      return new maplibregl.Marker({ element: el }).setLngLat([p.lng, p.lat]).addTo(map)
    })
    return () => ms.forEach((m) => m.remove())
  }, [map, pending])

  async function upload(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file) return
    setError(null)
    setBusy(true)
    try {
      const body = new FormData()
      body.append('file', file)
      set(await api<TraceLayer>(`/plans/${planId}/map/trace`, { method: 'POST', body }))
      setPending(null)
    } catch (err) {
      setError(message(err, 'The file did not upload. Try again.'))
    } finally {
      setBusy(false)
    }
  }

  function pickOnImage(e: MouseEvent<HTMLImageElement>) {
    if (!pending || !layer || pending.image.length !== pending.map.length || pending.image.length >= 3) return
    const r = e.currentTarget.getBoundingClientRect()
    const x = ((e.clientX - r.left) / r.width) * layer.imageWidth
    const y = ((e.clientY - r.top) / r.height) * layer.imageHeight
    setPending({ ...pending, image: [...pending.image, { x, y }] })
  }

  async function savePins() {
    if (!pending) return
    setError(null)
    setBusy(true)
    try {
      const pins = pending.image.map((p, i) => ({ x: p.x, y: p.y, latE7: Math.round(pending.map[i].lat * 1e7), lonE7: Math.round(pending.map[i].lng * 1e7) }))
      set(await put<TraceLayer>(`/plans/${planId}/map/trace/pins`, { pins }))
      setPending(null)
    } catch (err) {
      setError(message(err, 'The pins were not saved. Try again.'))
    } finally {
      setBusy(false)
    }
  }

  async function saveOpacity() {
    if (!layer) return
    try { set(await put<TraceLayer>(`/plans/${planId}/map/trace/opacity`, { opacityPct: opacity })) } catch (err) { setError(message(err, 'The opacity was not saved.')) }
  }

  async function remove() {
    setError(null)
    try { await del(`/plans/${planId}/map/trace`); set(null); setPending(null) } catch (err) { setError(message(err, 'The trace layer was not removed.')) }
  }

  const placed = pending ? Math.min(pending.image.length, pending.map.length) : layer?.pins.length ?? 0
  const step = pending
    ? pending.map.length >= 3 ? 'All three pins are placed. Save them to fit the map.'
      : pending.image.length > pending.map.length ? `Pin ${pending.map.length + 1}: now click the same spot on Satellite.`
      : `Pin ${pending.image.length + 1} of 3: click a spot you can find on both, on the field map below.`
    : null

  return (
    <div className="panel" data-testid="trace-panel">
      <h3 className="panel-head flex cursor-default items-center justify-between gap-2">
        <span>Trace layer · Planning only</span>
        <span className="rounded-full border border-ok px-1.5 text-[11px] font-bold uppercase tracking-wide text-ok">Not sent</span>
      </h3>
      <input ref={fileInput} type="file" accept="application/pdf,image/png,image/jpeg" hidden onChange={upload} data-testid="trace-file" />

      {!layer && (
        <>
          <div className="muted my-1 text-[12.5px]">Put the event's field map under Satellite and draw the AO from it. A PDF (page 1), PNG or JPEG, up to 10 MB.</div>
          <button className="sm" onClick={() => fileInput.current?.click()} disabled={busy}>Upload field map</button>
        </>
      )}

      {layer && (
        <>
          <div className="my-1 break-words text-[13.5px]" data-testid="trace-status">
            {layer.status === 'converting' && `Converting ${layer.fileName}…`}
            {layer.status === 'tiling' && `${layer.fileName} · fitting the map to your pins…`}
            {(layer.status === 'needsPins' || layer.status === 'ready') && `${layer.fileName} · ${placed} of 3 pins placed`}
            {layer.status === 'failed' && `${layer.fileName} could not be used.`}
          </div>
          {layer.status === 'failed' && layer.error && <div className="err my-1 text-[12.5px]" role="alert">{layer.error}</div>}

          {layer.status === 'ready' && !pending && (
            <div className="grid grid-cols-[auto_1fr_auto] items-center gap-2 text-[12.5px] text-muted">
              <span>Opacity</span>
              <input type="range" min={0} max={100} value={opacity} onChange={(e) => setOpacity(Number(e.target.value))}
                onPointerUp={saveOpacity} onKeyUp={saveOpacity} aria-label="Trace layer opacity" />
              <span>{opacity}%</span>
            </div>
          )}

          {pending && (
            <>
              <div className="my-1 text-[12.5px]" data-testid="trace-step">{step}</div>
              {imageUrl && (
                <div className="relative mt-1 overflow-hidden rounded-[6px] border border-line">
                  <img src={imageUrl} alt={`The field map, ${layer.fileName}`} onClick={pickOnImage} data-testid="trace-image" className="block h-auto w-full cursor-crosshair" />
                  {pending.image.map((p, i) => (
                    <span key={i} className={`${PIN} pointer-events-none absolute -translate-x-1/2 -translate-y-1/2`}
                      style={{ left: `${(p.x / layer.imageWidth) * 100}%`, top: `${(p.y / layer.imageHeight) * 100}%` }}>{i + 1}</span>
                  ))}
                </div>
              )}
              <div className="rowb mt-2 flex-wrap gap-1">
                <button className="sm" onClick={savePins} disabled={busy || pending.map.length < 3}>Save pins</button>
                <button className="sm btn-ghost" onClick={() => setPending(null)}>Cancel</button>
              </div>
            </>
          )}

          {!pending && (
            <div className="rowb mt-2 flex-wrap gap-1">
              {(layer.status === 'needsPins' || layer.status === 'ready') && (
                <button className="sm" onClick={() => setPending({ image: [], map: [] })}>{layer.status === 'ready' ? 'Place the pins again' : 'Place pins'}</button>
              )}
              <button className="sm btn-ghost" onClick={() => fileInput.current?.click()} disabled={busy}>Replace file</button>
              <button className="sm btn-ghost" onClick={remove}>Remove</button>
            </div>
          )}
        </>
      )}
      {error && <div className="err my-1 text-[12.5px]" role="alert">{error}</div>}
    </div>
  )
}
