import { useEffect, useRef } from 'react'
import 'maplibre-gl/dist/maplibre-gl.css'
import maplibregl from '@/vendor/map-editor/maplibre'
import { BASES } from '@/vendor/map-editor/basemaps'
import { computeGrid, polygonBBox, setBoundaryLayers, setGridLayers, setZoneLayers } from '@/vendor/map-editor/ao'
import type { Zone } from '@/vendor/map-editor/api'
import type { PlayerMapView } from '@/lib/playerMap'

/**
 * The read-only map on MP3 (#1030): Satellite, the AO, the grid lines, the zones and the points.
 *
 * It reuses the vendored editor's layer helpers, so the player sees the AO and the grid drawn exactly
 * as the leader drew them. Satellite comes from the one tile host the page security allows. The
 * points are DOM markers, as in the editor: a raster basemap has no glyph font, so a symbol layer
 * would draw no text.
 */
export default function PlayerMapCanvas({ view }: { view: PlayerMapView }) {
  const el = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!el.current) return
    const box = view.boundary ? polygonBBox(view.boundary) : null
    const m = new maplibregl.Map({
      container: el.current,
      style: BASES.Satellite,
      bounds: box ? [[box.west, box.south], [box.east, box.north]] : undefined,
      fitBoundsOptions: { padding: 24 },
      center: box ? undefined : [-98.5, 31.5],
      zoom: box ? undefined : 4,
      cooperativeGestures: true,
      attributionControl: { compact: true },
    })
    const markers: maplibregl.Marker[] = []
    /* The map measures its box once, when it is made. The box can still change size after that (the
     * stylesheet and the page layout settle later), and the canvas then fills only part of it. So it
     * measures again on every change and fits the AO again. */
    const refit = () => {
      m.resize()
      if (box) m.fitBounds([[box.west, box.south], [box.east, box.north]], { padding: 24, animate: false })
    }
    const ro = new ResizeObserver(refit)
    ro.observe(el.current)
    m.on('load', () => {
      refit()
      setBoundaryLayers(m, view.boundary)
      const c: [number, number] = [m.getCenter().lng, m.getCenter().lat]
      const g = computeGrid(view.grid, c, view.boundary)
      setGridLayers(m, g?.lines ?? null, {
        widthPx: view.grid.lineWidthPx,
        opacityPct: view.grid.lineOpacityPct,
        colorHex: view.grid.lineColor === 'black' ? '#000000' : '#ffffff',
      })
      setZoneLayers(m, view.zones.map((z) => ({ ...z, createdAt: '' }) as Zone))
      for (const p of view.pois) {
        const tag = document.createElement('div')
        tag.className = p.objective
          ? 'rounded-[6px] border-2 border-white bg-err px-1.5 py-0.5 text-[12px] font-bold text-white shadow'
          : 'rounded-[6px] border-2 border-white bg-panel px-1.5 py-0.5 text-[12px] font-semibold text-fg shadow'
        tag.textContent = p.name ?? p.icon
        tag.setAttribute('data-testid', 'map-point')
        markers.push(new maplibregl.Marker({ element: tag }).setLngLat([p.lonE7 / 1e7, p.latE7 / 1e7]).addTo(m))
      }
    })
    return () => {
      ro.disconnect()
      markers.forEach((mk) => mk.remove())
      m.remove()
    }
  }, [view])

  return <div ref={el} className="h-full w-full" data-testid="player-map-canvas" />
}
