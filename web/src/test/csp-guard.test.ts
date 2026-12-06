import { describe, expect, it } from 'vitest'

/**
 * The CSP cannot be undone quietly (#983).
 *
 * The header is `script-src 'self'`, and there are tests that it is sent and that an injected inline
 * script is blocked. What was missing is the guard that stops the CSP being made pointless by a
 * change nobody reads as a security change:
 *
 *   - a Markdown plugin that renders raw HTML (`rehype-raw`), which M1 will invite when briefings
 *     start rendering Markdown and somebody needs a table or an anchor to work;
 *   - a third-party `<script src>` in index.html, which is how analytics and widgets arrive.
 *
 * The lint config catches the IMPORT of rehype-raw and any `dangerouslySetInnerHTML`. It cannot see
 * a dependency that is merely installed, or a script tag in HTML, so this covers those.
 *
 * WHY IT SCANS package.json AND NOT JUST THE SOURCE. A dependency lands in package.json one commit
 * before anyone imports it, usually in the same PR as the feature that wanted it. Failing at the
 * moment it is ADDED puts the conversation in the right PR, rather than in the one that finally
 * uses it.
 */

/*
 * Read through Vite's raw glob rather than node:fs, which is how session.shared.test.ts already does
 * it and for the same reason: tsconfig.app.json carries no Node types, so `pnpm build` type-checks
 * this file and a node:fs import fails the BUILD while vitest passes.
 *
 * I found that the slow way. I ran vitest and eslint before pushing and not `pnpm build`, so CI
 * caught what two green local checks had missed — the build is a third surface and it type-checks
 * everything under src.
 */
const raw = import.meta.glob(['/package.json', '/index.html', '/dist/index.html'], {
  query: '?raw',
  import: 'default',
  eager: true,
}) as Record<string, string>

const read = (p: string) => raw['/' + p]

/** Packages that exist to turn Markdown or a string back into live HTML. */
const RAW_HTML_PACKAGES = [
  'rehype-raw',
  'rehype-dangerous-html',
  'react-html-parser',
  'html-react-parser',
  'dangerously-set-html-content',
]

describe('the CSP cannot be undone by a dependency or a script tag', () => {
  it('has no raw-HTML Markdown plugin in package.json', () => {
    const pkg = JSON.parse(read('package.json')) as {
      dependencies?: Record<string, string>
      devDependencies?: Record<string, string>
    }
    const installed = Object.keys({ ...pkg.dependencies, ...pkg.devDependencies })

    const found = installed.filter((name) => RAW_HTML_PACKAGES.includes(name))
    expect(
      found,
      `these render raw HTML and defeat script-src 'self'. If a briefing genuinely needs richer ` +
        `formatting, extend the Markdown schema rather than reopening HTML.`,
    ).toEqual([])
  })

  it('loads no third-party script from index.html', () => {
    const html = read('index.html')

    // Every <script> in the shell must be same-origin: a relative src, and no inline body.
    const scripts = [...html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi)]
    expect(scripts.length, 'the shell should still have its module script').toBeGreaterThan(0)

    const offenders: string[] = []
    for (const [, attrs, body] of scripts) {
      const src = /\bsrc\s*=\s*["']([^"']+)["']/i.exec(attrs)?.[1]
      if (!src) {
        if (body.trim().length > 0) offenders.push(`inline script: ${body.trim().slice(0, 40)}`)
        continue
      }
      // Anything with a scheme or a protocol-relative prefix is off-origin.
      if (/^[a-z]+:/i.test(src) || src.startsWith('//')) offenders.push(`third-party src: ${src}`)
    }

    expect(
      offenders,
      `script-src 'self' means the page may load scripts only from this origin; an inline script ` +
        `or a CDN tag is blocked at runtime and would simply break instead of working.`,
    ).toEqual([])
  })

  it('loads no third-party script from the built shell, if one has been built', () => {
    // The built index.html is what is actually served. It only exists after `vite build`, so this
    // checks it when it is there rather than forcing a build in the unit-test run; the glob simply
    // has no entry for it until then.
    const built = read('dist/index.html')
    if (!built) return
    const offenders = [...built.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi)]
      .map(([, attrs, body]) => {
        const src = /\bsrc\s*=\s*["']([^"']+)["']/i.exec(attrs)?.[1]
        if (!src) return body.trim().length > 0 ? `inline script in dist` : null
        return /^[a-z]+:/i.test(src) || src.startsWith('//') ? `third-party src in dist: ${src}` : null
      })
      .filter((x): x is string => x !== null)

    expect(offenders).toEqual([])
  })
})
