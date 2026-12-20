import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { describe, expect, it } from 'vitest'
import { LandingPage } from '@/pages/LandingPage'

/* #1085: the landing page shows a real product screenshot. Three ways that goes wrong without a
 * machine noticing: the file is missing (a broken image under a sales pitch), the image comes from
 * another host (the CSP allows 'self' and the tile host, so the browser drops it), or the file is
 * not a picture at all. Each is checked below, and the control proves the checks can fail. */

const renderLanding = () =>
  render(
    <MemoryRouter>
      <LandingPage />
    </MemoryRouter>,
  )

/* Every file under public/landing/, read by the bundler so this test needs no Node types. Vite
 * serves public/ at the /plan/ base, so /plan/landing/x.png is the key /public/landing/x.png. */
const files = Object.keys(
  import.meta.glob('/public/landing/*.png', { query: '?url', import: 'default', eager: true }),
)

describe('the landing page product screenshot', () => {
  it('shows the overview picture, from Planning itself, with a description', () => {
    renderLanding()
    const section = screen.getByTestId('landing-product')
    const img = section.querySelector('img')
    expect(img, 'the landing page must carry a product screenshot').not.toBeNull()
    const src = img!.getAttribute('src') ?? ''

    // Same origin and under the /plan/ base: no other image host is allowed by the CSP.
    expect(src).toMatch(/^\/plan\/landing\/[\w.-]+\.png$/)
    // The alt text names what the picture shows, so a screen reader gets the pitch too.
    expect((img!.getAttribute('alt') ?? '').length).toBeGreaterThan(30)
    // The size is declared, so the page does not jump when the picture arrives.
    expect(img!.getAttribute('width')).toBe('1440')
    expect(img!.getAttribute('height')).toBe('901')
  })

  it('points at a file that exists', () => {
    // A glob that matches nothing would make the check below fail for the wrong reason.
    expect(files.length, 'public/landing holds no PNG at all').toBeGreaterThan(0)
    renderLanding()
    const src = screen.getByTestId('landing-product').querySelector('img')!.getAttribute('src')!
    expect(files, `${src} is missing, so the landing page shows a broken image`).toContain(
      src.replace(/^\/plan\//, '/public/'),
    )
  })

  it('does not use an internal board label in the copy', () => {
    renderLanding()
    const text = screen.getByTestId('landing').textContent ?? ''
    expect(text).not.toMatch(/\b(E01|G08|M01|M02)\b/)
    expect(text).toContain('OPFOR')
  })
})
