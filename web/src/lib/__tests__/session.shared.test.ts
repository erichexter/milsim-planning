import { describe, expect, it } from 'vitest'

/**
 * This file's twin lives in airsoft-app at `apps/web/src/lib/session.ts`, and the two must stay
 * byte-identical. Planning at /plan and BLUFOR Tracking at /airsoft share one origin and therefore one
 * localStorage, so a fix in one that does not reach the other leaves the two products disagreeing about
 * who is signed in.
 *
 * That is not hypothetical. The files had already drifted (airsoft-app PR #31 review, m7), and the
 * sign-out race in that review (M2) had to be fixed in both: a token renewal already in flight could
 * write the tokens back after somebody signed out, handing them another fortnight on a shared laptop.
 *
 * WHEN THIS FAILS, the file changed. Copy it across and update the hash in BOTH repositories:
 *
 *   cp web/src/lib/session.ts ../airsoft-app/apps/web/src/lib/session.ts
 *   sha256sum web/src/lib/session.ts
 *
 * A hash is a blunt instrument, and that is the point: it cannot be satisfied by intending to port the
 * change, only by actually porting it.
 *
 * Read through Vite's raw glob and hashed with Web Crypto rather than node:fs and node:crypto, because
 * tsconfig.app.json carries no Node types.
 */
describe('the shared session module', () => {
  const EXPECTED_SHA256 = 'e842b3e1394a4c83f35e7d70898208652f7a2a31c9b0cddde4802131d4cd5baa'

  const sources = import.meta.glob(['/src/lib/session.ts'], {
    query: '?raw',
    import: 'default',
    eager: true,
  }) as Record<string, string>

  it('has not changed without BLUFOR Tracking being updated too', async () => {
    const source = Object.values(sources)[0]
    expect(source, 'session.ts should be readable through the raw glob').toBeTruthy()

    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(source))
    const actual = [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, '0')).join('')

    expect(actual).toBe(EXPECTED_SHA256)
  })
})
