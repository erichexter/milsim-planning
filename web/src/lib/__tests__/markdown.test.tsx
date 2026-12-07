import { describe, expect, it } from 'vitest'
import { render } from '@testing-library/react'
import { Markdown } from '../markdown'
import { safeHref } from '../safeHref'

/**
 * The briefing renderer (B01 preview, B02 player view). It must show the editor's Markdown and must never
 * turn text into a script or a dangerous link: 200 people read what one person writes.
 */

const html = (source: string) => render(<Markdown source={source} />).container

describe('Markdown', () => {
  it('renders headings, paragraphs, bold, italic and both kinds of list', () => {
    const c = html('# Situation\nOPFOR holds the **ridge** and *the road*.\n\n## Scoring\n- relay: 1 point\n- HAMMER: 10 points\n\n1. Move\n2. Hold')
    expect(c.querySelector('h2')?.textContent).toBe('Situation')
    expect(c.querySelector('h3')?.textContent).toBe('Scoring')
    expect(c.querySelector('strong')?.textContent).toBe('ridge')
    expect(c.querySelector('em')?.textContent).toBe('the road')
    expect([...c.querySelectorAll('ul li')].map((li) => li.textContent)).toEqual(['relay: 1 point', 'HAMMER: 10 points'])
    expect([...c.querySelectorAll('ol li')].map((li) => li.textContent)).toEqual(['Move', 'Hold'])
  })

  it('opens a safe link in a new tab without leaking the opener (positive control)', () => {
    const a = html('See [the rules](https://example.com/rules) and <https://example.com/map>.').querySelectorAll('a')
    expect(a).toHaveLength(2)
    expect(a[0].getAttribute('href')).toBe('https://example.com/rules')
    expect(a[0].getAttribute('rel')).toContain('noopener')
    expect(a[0].getAttribute('target')).toBe('_blank')
    expect(a[1].getAttribute('href')).toBe('https://example.com/map')
  })

  it.each([
    ['javascript', '[click](javascript:alert(1))'],
    ['mixed-case javascript', '[click](JaVaScRiPt:alert(1))'],
    ['data', '[click](data:text/html,<script>alert(1)</script>)'],
    ['vbscript', '[click](vbscript:msgbox(1))'],
    ['protocol-relative', '[click](//evil.example/x)'],
  ])('never makes a link of a %s address, and keeps the label as text', (_name, source) => {
    const c = html(source)
    expect(c.querySelector('a')).toBeNull()
    expect(c.textContent).toContain('click')
  })

  it('shows raw HTML as text and creates no element from it', () => {
    const c = html('<script>alert(1)</script> <img src=x onerror=alert(2)> **bold**')
    expect(c.querySelector('script')).toBeNull()
    expect(c.querySelector('img')).toBeNull()
    expect(c.textContent).toContain('<script>alert(1)</script>')
    expect(c.querySelector('strong')?.textContent).toBe('bold')
  })

  it('renders nothing for an empty text', () => {
    expect(html('').querySelectorAll('p,ul,ol,h2')).toHaveLength(0)
  })
})

describe('safeHref', () => {
  it.each([
    ['https://example.com/a?b=1', 'https://example.com/a?b=1'],
    ['http://example.com/', 'http://example.com/'],
    ['mailto:chief@example.com', 'mailto:chief@example.com'],
    ['/plans/p1/map', '/plans/p1/map'],
    ['#schedule', '#schedule'],
  ])('allows %s', (input, expected) => expect(safeHref(input)).toBe(expected))

  it.each(['javascript:alert(1)', ' javascript:alert(1)', 'data:text/html,x', 'file:///etc/passwd', '//evil.example', '', '   ', 'not a url'])(
    'refuses %j',
    (input) => expect(safeHref(input)).toBeNull(),
  )
})
