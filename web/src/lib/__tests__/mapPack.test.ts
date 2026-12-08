import { describe, expect, it } from 'vitest'
import { baseLayerLine, featuresLine, packLine, preview, resourceLine, sizeWords, uploadType } from '@/lib/mapPack'

describe('mapPack words (#1027)', () => {
  it('reads the README sample as the board does: ≈ 30 tiles, about 1.5 MB', () => {
    expect(packLine({ minZoom: 13, maxZoom: 16, pack: { tiles: 30, bytes: 30 * 51_200, warn: false, topZoomDropped: false, effectiveMaxZoom: 16 } }))
      .toBe('13 – 16 · ≈ 30 tiles, about 1.5 MB per phone')
  })

  it('uses decimal megabytes, like Tracking', () => {
    expect(sizeWords(38_000)).toBe('38 KB')
    expect(sizeWords(1_536_000)).toBe('1.5 MB')
    expect(sizeWords(614_400_000)).toBe('614 MB')
    expect(sizeWords(2_048_000_000)).toBe('2.0 GB')
  })

  it('says what the tile test found', () => {
    expect(baseLayerLine({ baseLayer: 'Satellite', tileTest: null })).toBe('Satellite · not tested yet')
    expect(baseLayerLine({ baseLayer: 'Event map', tileTest: { passed: false, at: '', minZoom: 13, maxZoom: 18, error: 'Zoom 18 failed: the tile server answered 404.' } }))
      .toBe('Event map · test failed. Zoom 18 failed: the tile server answered 404.')
  })

  it('counts points and zones in plain words', () => {
    expect(featuresLine({ points: 1, zones: 0, leadersOnly: 0 })).toBe('1 point, 0 zones')
    expect(featuresLine({ points: 9, zones: 2, leadersOnly: 2 })).toBe('9 points, 2 zones · 2 leaders-only items stay in Planning')
  })

  it('types a KMZ by its extension when the browser does not', () => {
    expect(uploadType({ name: 'AO.KMZ', type: '' })).toBe('application/vnd.google-earth.kmz')
    expect(uploadType({ name: 'map.png', type: 'image/png' })).toBe('image/png')
    expect(uploadType({ name: 'notes.docx', type: 'application/msword' })).toBeNull()
  })

  it('describes a file whose upload never finished', () => {
    expect(resourceLine({ id: 'a', externalUrl: null, instructions: null, friendlyName: 'x.pdf', contentType: 'application/pdf', order: 0, isFile: true, sizeBytes: null, leadersOnly: false }))
      .toBe('PDF · upload did not finish')
  })

  it('frames the AO on Satellite tiles at the deepest zoom that fits', () => {
    const ring: [number, number][] = [[-97.8, 30.25], [-97.784, 30.25], [-97.784, 30.264], [-97.8, 30.264], [-97.8, 30.25]]
    const p = preview(ring, 560, 342)!
    // 1.55 km tall: about 375 px at zoom 15, too tall for 342 px with a margin, so zoom 14.
    expect(p.z).toBe(14)
    expect(p.tiles.every((t) => t.href.startsWith('https://tiles.hexception.com/usgs/imagery/14/'))).toBe(true)
    expect(p.tiles.length).toBeGreaterThanOrEqual(4)
    const xs = p.ring.split(' ').map((pt) => Number(pt.split(',')[0]))
    expect(Math.min(...xs)).toBeGreaterThan(0)
    expect(Math.max(...xs)).toBeLessThan(560)
  })
})
