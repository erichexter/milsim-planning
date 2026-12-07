import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { eventDates } from '../eventDates'

describe('B04 print styles', () => {
  const css = readFileSync(join(import.meta.dirname, '..', '..', 'index.css'), 'utf8')

  const lum = (hex: string) => {
    const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255).map((c) => (c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4))
    return 0.2126 * r + 0.7152 * g + 0.0722 * b
  }
  const ratio = (a: string, b: string) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05) }

  it('has the print warn colour #9A6110 and it passes AA (4.5:1) on white', () => {
    expect(css.length).toBeGreaterThan(1000)
    const warn = css.match(/\.brief-warn\s*\{[^}]*color:\s*(#[0-9A-Fa-f]{6})/)
    expect(warn, 'the .brief-warn rule names a colour').not.toBeNull()
    expect(warn![1].toUpperCase()).toBe('#9A6110')
    expect(ratio(warn![1], '#FFFFFF')).toBeGreaterThanOrEqual(4.5)
  })

  it('checks the contrast maths against known values (the check can fail)', () => {
    expect(ratio('#000000', '#FFFFFF')).toBeCloseTo(21, 0)
    expect(ratio('#E0A040', '#FFFFFF')).toBeLessThan(4.5) // the dark theme warn: fails on paper
  })

  it('sets A4 on the named brief page with a page counter', () => {
    expect(css).toMatch(/@page brief\s*\{[^}]*size:\s*A4/)
    expect(css).toMatch(/counter\(page\)\s*" of "\s*counter\(pages\)/)
    expect(css).toMatch(/\.brief-page\s*\{\s*page:\s*brief/)
  })

  it('formats event dates', () => {
    expect(eventDates('2026-12-12', '2026-12-13')).toBe('Dec 12–13, 2026')
    expect(eventDates('2026-12-30', '2027-01-02')).toBe('Dec 30–Jan 2, 2026')
    expect(eventDates('2026-12-12', null)).toBe('Dec 12, 2026')
    expect(eventDates(null, null)).toBe('')
  })
})
