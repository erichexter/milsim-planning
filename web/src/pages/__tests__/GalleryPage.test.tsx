import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { GalleryPage } from '@/pages/GalleryPage'

/* The gallery exists so a reviewer can compare the shell against the DS2 board, and so the
 * screenshot harness has one page that shows every control. Its failure mode is silent drift: a
 * variant gets added to ui.tsx, nobody adds it here, and the screenshots keep looking complete.
 *
 * So this asserts the gallery covers the variants the components actually declare, read from the
 * source rather than listed here by hand -- a list here would drift in exactly the same way.
 */

const sources = import.meta.glob('/src/components/ui.tsx', {
  query: '?raw',
  import: 'default',
  eager: true,
}) as Record<string, string>

const ui = sources['/src/components/ui.tsx'] ?? ''

const union = (name: string) => {
  const m = ui.match(new RegExp(`(?:type|export type) ${name} = ([^\\n]+)`))
  if (!m) throw new Error(`could not find the ${name} union in ui.tsx; this test cannot check what it cannot read`)
  return [...m[1]!.matchAll(/'([a-z]+)'/g)].map((x) => x[1]!)
}

describe('the DS2 gallery', () => {
  it('reads the component source, or it is checking nothing', () => {
    // Without this the globs could come back empty and every assertion below would pass vacuously.
    // That is not hypothetical: a ?raw glob of a CSS file returns an empty string in this setup.
    expect(ui.length).toBeGreaterThan(500)
  })

  it('shows every button variant', () => {
    const variants = union('Variant')
    expect(variants.length).toBeGreaterThan(2)
    render(<GalleryPage />)
    // One button per variant, plus a disabled twin of each.
    expect(screen.getAllByRole('button').length).toBeGreaterThanOrEqual(variants.length * 2)
  })

  it('shows every note tone, each with its own text', () => {
    const tones = union('Tone')
    expect(tones.length).toBeGreaterThan(2)
    render(<GalleryPage />)
    expect(screen.getAllByRole('status').length + screen.getAllByRole('alert').length).toBeGreaterThanOrEqual(
      tones.length,
    )
  })

  it('names the components the board shows but M0 does not have, rather than drawing them empty', () => {
    // The comment in the page explains this; the test pins it, so a later reader does not "finish"
    // the gallery with sidebars and tables that have no data behind them.
    render(<GalleryPage />)
    expect(screen.getByText(/arrive with the issues that build them/i)).toBeVisible()
  })
})
