import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * Every colour class must name a token that exists (#993).
 *
 * Tailwind does not complain about `bg-accent` when there is no `--color-accent`: it emits
 * nothing, and the element renders with no background at all. I shipped exactly that twice. The
 * cap bar on the Recruiting page was invisible in production, and nothing caught it, because a
 * missing colour breaks no test and throws no error.
 */

const SRC = join(import.meta.dirname, '..', '..')
const CSS = join(SRC, 'index.css')

/** Prefixes that take a colour token. */
const COLOUR_PREFIXES = [
  // Longest first, so ring-offset-panel captures `panel` and not `offset-panel`.
  'ring-offset', 'border-l', 'border-r', 'border-t', 'border-b', 'border-x', 'border-y',
  'bg', 'text', 'border', 'ring', 'fill', 'stroke', 'from', 'to', 'via', 'outline',
  'decoration', 'divide', 'accent', 'caret', 'shadow',
]

/** Tailwind's own built-in colour words, which need no token of ours. */
const BUILT_IN = new Set([
  'white', 'black', 'transparent', 'current', 'inherit', 'none', 'auto',
  'left', 'right', 'center', 'top', 'bottom', 'start', 'end', 'justify',
  'wrap', 'nowrap', 'balance', 'pretty', 'clip', 'ellipsis', 'solid', 'dashed',
  'dotted', 'double', 'hidden', 'sm', 'md', 'lg', 'xl', 'full', 'px', 'screen',
  'xs', 'base', 'inner', 'line', 'through', 'no', 'underline', 'overline',
  // Border SIDES and styles: border-b is a width utility, not a colour.
  'b', 't', 'l', 'r', 'x', 'y', 's', 'e', 'collapse', 'separate',
  // Text sizing and wrapping, which share the text- prefix with colour.
  '2xl', '3xl', '4xl', '5xl', '6xl', '7xl', '8xl', '9xl', 'nowrap',
])

function tokens(): Set<string> {
  const css = readFileSync(CSS, 'utf8')
  return new Set([...css.matchAll(/--color-([a-z0-9-]+)\s*:/g)].map((m) => m[1]))
}

function sourceFiles(dir: string, out: string[] = []): string[] {
  for (const name of readdirSync(dir)) {
    /* vendor/ is Tracking's map editor (#1028): plain CSS and MapLibre paint properties, not Tailwind
     * classes, so "fill-color" there is a map style, not a missing token. */
    if (name === 'node_modules' || name === '__tests__' || name === 'vendor') continue
    const full = join(dir, name)
    if (statSync(full).isDirectory()) sourceFiles(full, out)
    else if (/\.(tsx?|css)$/.test(name) && name !== 'index.css') out.push(full)
  }
  return out
}

describe('design tokens', () => {
  it('every colour class names a token that exists', () => {
    const known = tokens()
    expect(known.size).toBeGreaterThan(10)   // the file was read, not empty

    const files = sourceFiles(SRC)
    expect(files.length).toBeGreaterThan(10) // the walk found something

    const unknown: string[] = []
    /* The lookbehind stops a prefix matching INSIDE an identifier. `places-to-claim` is a testid,
     * not a gradient: without it the short `to-` prefix captured "claim". A guard that flags a
     * testid is a guard people turn off. */
    const pattern = new RegExp(`(?<![\\w-])(?:${COLOUR_PREFIXES.join('|')})-([a-z][a-z0-9-]*)\\b`, 'g')

    for (const file of files) {
      /* Comments are stripped first. A token name written in prose is not a class, and a guard
       * that flags one teaches people to ignore it. */
      const text = readFileSync(file, 'utf8')
        .replace(/\/\*[\s\S]*?\*\//g, ' ')
        .replace(/^\s*\/\/.*$/gm, ' ')
      for (const m of text.matchAll(pattern)) {
        const name = m[1]
        /* A capture holding a DIGIT came from a sizing utility, not a colour: border-l-4
         * captures "l-4" and ring-offset-2 captures "offset-2". No colour token has a digit.
         * A guard that flags these is one people learn to ignore. */
        if (/\d/.test(name)) continue
        if (BUILT_IN.has(name) || /^\d/.test(name)) continue
        // A token may be a prefix of a longer one: err matches err-bg.
        if (known.has(name)) continue
        if ([...known].some((k) => name.startsWith(`${k}-`) || k.startsWith(`${name}-`))) continue
        unknown.push(`${file.replace(SRC, 'src')}: ${m[0]}`)
      }
    }

    expect(unknown).toEqual([])
  })

  /* Every radius class must name a DS1 radius token (#1118).
   *
   * Components wrote 8px as an arbitrary value or as Tailwind's own lg size. Tailwind then pruned
   * the tokens nobody referenced, so changing --radius-card moved nothing and the DS1 page showed an
   * empty Radius group. Only full and none are allowed besides the tokens: they are shapes, not sizes. */
  it('every radius class names a radius token', () => {
    const css = readFileSync(CSS, 'utf8')
    const radii = new Set([...css.matchAll(/--radius-([a-z0-9-]+)\s*:/g)].map((m) => m[1]))
    expect(radii.has('control')).toBe(true) // the file was read and the tokens are there

    const files = sourceFiles(SRC)
    const bad: string[] = []
    /* A side prefix (t, bl, se...) is optional; the size after it is optional too, because a bare
     * `rounded` is Tailwind's own 4px and bypasses the tokens just as rounded-[4px] does. */
    const pattern = /(?<![\w-])rounded(?:-(?:[trblxy]|tl|tr|bl|br|s|e|ss|se|es|ee))?(?:-(\[[^\]]*\]|[a-z0-9]+))?(?![\w-])/g
    for (const file of files) {
      const text = readFileSync(file, 'utf8')
        .replace(/\/\*[\s\S]*?\*\//g, ' ')
        .replace(/^\s*\/\/.*$/gm, ' ')
      for (const m of text.matchAll(pattern)) {
        const size = m[1]
        if (size === 'full' || size === 'none') continue
        if (size && radii.has(size)) continue
        bad.push(`${file.replace(SRC, 'src')}: ${m[0]}`)
      }
    }
    expect(bad).toEqual([])
  })
})
