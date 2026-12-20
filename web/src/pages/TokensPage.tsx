import { useState } from 'react'
import { BluforMark } from '@/components/ui'

/* The DS1 tokens board (#985), as a page the harness can shoot.
 *
 * THE SWATCHES ARE READ FROM THE LIVE TOKENS, not listed here. A hand-kept list is the same defect
 * this page exists to catch: it would drift from index.css, and the screenshot would keep looking
 * complete while the palette moved underneath it. Chrome exposes custom properties on the computed
 * style of :root, so the page enumerates them.
 *
 * Reading them at runtime means the page also proves they resolve -- a token that exists in the
 * stylesheet but computes to nothing shows up here as a blank swatch rather than as nothing at all.
 */

type Token = { name: string; value: string }

function readTokens(prefix: string): Token[] {
  const cs = getComputedStyle(document.documentElement)
  const names = Array.from(cs).filter((n) => n.startsWith(prefix))
  return names
    .map((name) => ({ name, value: cs.getPropertyValue(name).trim() }))
    .filter((t) => t.value.length > 0)
    .sort((a, b) => a.name.localeCompare(b.name))
}

/* An empty group is a finding, not a blank space.
 *
 * Tailwind only emits a theme variable that something references, so a token nobody uses is pruned
 * and never reaches the browser. That is how this page found that the radius and type-scale tokens
 * were declared in index.css and then bypassed: components wrote `rounded-[8px]` and `text-[26px]`
 * rather than `rounded-control` and `text-page`. Radius was closed in #1118 and a test now holds it. Saying so is more useful than hiding the gap. */
function Nothing({ kind, instead }: { kind: string; instead: string }) {
  return (
    <p className="m-0 max-w-[65ch] text-[13px] text-muted">
      No {kind} token reaches the browser. Tailwind drops a theme variable nothing references, so
      these are declared in <code>index.css</code> and then bypassed — components write{' '}
      <code>{instead}</code> directly. Worth closing, but it is a change to the components, not to
      this page.
    </p>
  )
}

function Swatch({ token }: { token: Token }) {
  return (
    <div className="flex w-[150px] flex-col gap-1.5">
      <div
        className="h-12 w-full rounded-control border border-line"
        style={{ background: token.value }}
        aria-hidden
      />
      <code className="text-[11.5px] leading-tight break-all">{token.name.replace('--color-', '')}</code>
      <code className="text-[11px] text-muted uppercase">{token.value}</code>
    </div>
  )
}

export function TokensPage() {
  /* Read once, during the first render. The stylesheet is in <head> and has already applied by the
   * time the bundle runs, and an effect that then calls setState just renders the page twice. */
  const [colors] = useState<Token[]>(() => readTokens('--color-'))
  const [radii] = useState<Token[]>(() => readTokens('--radius-'))
  const [text] = useState<Token[]>(() => readTokens('--text-'))

  return (
    <main className="mx-auto flex max-w-[1100px] flex-col gap-10 px-4 py-8" data-testid="tokens">
      <header className="flex flex-col gap-2">
        <div className="flex items-center gap-3">
          <BluforMark size={26} />
          <h1 className="m-0 text-[26px] font-semibold">DS1 tokens</h1>
        </div>
        <p className="m-0 max-w-[65ch] text-[14.5px] text-muted">
          Read from the running stylesheet, not listed by hand — so this page cannot drift from the
          palette it documents. Compare against the DS1 board at 1440 and 390 wide.
        </p>
      </header>

      <section className="flex flex-col gap-3">
        <h2 className="m-0 text-[17px] font-semibold">
          Color <span className="text-[13px] font-normal text-muted" data-testid="color-count">({colors.length})</span>
        </h2>
        <div className="flex flex-wrap gap-4">
          {colors.map((t) => (
            <Swatch key={t.name} token={t} />
          ))}
        </div>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="m-0 text-[17px] font-semibold">Type scale</h2>
        {text.length === 0 && <Nothing kind="type-scale" instead="text-[26px]" />}
        <div className="flex flex-col gap-2">
          {text.map((t) => (
            <div key={t.name} className="flex items-baseline gap-4 border-b border-line pb-2">
              <code className="w-[120px] shrink-0 text-[11.5px] text-muted">{t.name.replace('--text-', '')}</code>
              <code className="w-[64px] shrink-0 text-[11.5px] text-muted">{t.value}</code>
              <span style={{ fontSize: t.value }}>Task Force Raven</span>
            </div>
          ))}
        </div>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="m-0 text-[17px] font-semibold">
          Radius <span className="text-[13px] font-normal text-muted" data-testid="radius-count">({radii.length})</span>
        </h2>
        {radii.length === 0 && <Nothing kind="radius" instead="rounded-control" />}
        <div className="flex flex-wrap gap-4">
          {radii.map((t) => (
            <div key={t.name} className="flex w-[150px] flex-col gap-1.5">
              <div
                className="h-12 w-full border border-control bg-raised"
                style={{ borderRadius: t.value }}
                aria-hidden
              />
              <code className="text-[11.5px]">{t.name.replace('--radius-', '')}</code>
              <code className="text-[11px] text-muted">{t.value}</code>
            </div>
          ))}
        </div>
      </section>
    </main>
  )
}
