import { Link } from 'react-router'
import { Check, Layers, Map as MapIcon, Radio, Send, Users } from 'lucide-react'
import { BluforMark, Card } from '@/components/ui'
import { SignedOutHeader } from '@/components/AppShell'
import { buttonClass } from '@/components/buttonStyle'

/* M01 / M02, the landing page (#991).
 *
 * TWO COMPOSITIONS, NOT ONE REFLOWED. The boards are not the same page at two widths: M02 carries
 * shorter copy ("Recruit, organize and brief your faction on the web" against M01's longer lead),
 * different card text, a "Start planning" call to action inside the beta panel, and no "What
 * Planning does" grid at all. Building the desktop copy responsively would have been quicker and
 * would not have matched the board, which is the thing the acceptance criterion asks for.
 *
 * EVERY WORD HERE IS READ OFF THE BOARD, not written from memory. This page makes promises to
 * somebody deciding whether to run their side on it, and a sentence that sounds right but claims
 * something M1 does not ship is a lie with a signup button under it.
 *
 * The one link with no destination is handled deliberately -- see SmallFields below.
 */

/** The quiet path-B line. M1 ships no small-field screen, so this must not pretend otherwise. */
function SmallFields({ className }: { className?: string }) {
  /* The board draws this as a link. There is no path B screen in M1 (#991 scope: "no path B screen
   * in M1"), so a <Link> here would go to a 404 -- and the acceptance criterion is that every M1
   * board links only to M1 screens.
   *
   * It is a mailto, not a dead href and not a disabled link: somebody running a whole small field
   * is exactly the person worth hearing from before that screen is designed, and a link that does
   * nothing teaches them the product is broken. */
  return (
    <p className={className}>
      <span className="text-muted">Running the whole event? </span>
      <a href="mailto:support@hexception.com?subject=Running%20a%20small%20field" className="font-semibold">
        For small fields →
      </a>
    </p>
  )
}

function ProductCard({
  mark,
  title,
  where,
  children,
  points,
  more,
}: {
  mark: React.ReactNode
  title: string
  where: string
  children: React.ReactNode
  points?: string[]
  more: { label: string; to: string }
}) {
  return (
    <Card className="flex flex-col gap-4 p-5">
      <div className="flex items-center gap-3">
        <span className="flex h-10 w-10 items-center justify-center rounded-[10px] bg-raised" aria-hidden>
          {mark}
        </span>
        <span className="flex flex-col">
          <span className="text-[17px] font-semibold">{title}</span>
          <span className="text-[13px] text-muted">{where}</span>
        </span>
      </div>
      <p className="m-0 text-[14.5px]">{children}</p>
      {points && (
        <ul className="m-0 flex list-none flex-col gap-2 p-0">
          {points.map((p) => (
            <li key={p} className="flex items-start gap-2 text-[14px]">
              <Check size={16} aria-hidden className="mt-0.5 shrink-0 text-ok" />
              <span>{p}</span>
            </li>
          ))}
        </ul>
      )}
      <a href={more.to} className="font-semibold no-underline">
        {more.label} →
      </a>
    </Card>
  )
}

export function LandingPage() {
  return (
    <>
      {/* The same signed-out header A01 uses, rather than a second one that drifts from it. */}
      <SignedOutHeader />
      <main data-testid="landing" className="mx-auto flex max-w-[1180px] flex-col gap-14 px-4 py-10">
      {/* ── Lead ─────────────────────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-5">
        <span className="text-[11.5px] font-bold tracking-[0.12em] text-lime">BLUFOR</span>
        <h1 className="m-0 max-w-[22ch] text-[40px] leading-[1.05] font-bold text-balance md:text-[56px]">
          Run your side like a unit.
        </h1>

        {/* M01's lead, desktop only. */}
        <p className="m-0 hidden max-w-[62ch] text-[17px] text-muted md:block">
          You lead a faction at an event. Recruit, build squads, brief, draw your map, and run it in
          BLUFOR Tracking on game day, even without signal. The event and OPFOR don&rsquo;t need it.
          Your players: one account, one app.
        </p>
        {/* M02's lead, which is its own sentence rather than a truncation of the above. */}
        <p className="m-0 max-w-[62ch] text-[17px] text-muted md:hidden">
          Recruit, organize and brief your faction on the web. Your players use BLUFOR Tracking, also
          without signal.
        </p>

        <div className="flex flex-col gap-3 md:flex-row md:items-center">
          <Link to="/sign-in" className={buttonClass()}>
            Plan my side, free
          </Link>
          <a href="/airsoft/" className={buttonClass('ghost')}>
            Get BLUFOR Tracking
          </a>
          <SmallFields className="m-0 hidden text-[14px] md:block" />
        </div>
      </section>

      {/* ── The two products ─────────────────────────────────────────────────────────────── */}
      <section className="grid gap-4 md:grid-cols-2">
        <div className="hidden md:block">
          <ProductCard
            mark={<MapIcon size={18} className="text-link" />}
            title="BLUFOR Planning"
            where="Web · before the event"
            points={['Online, any browser', 'For faction leaders, their staff and players']}
            more={{ label: 'See Planning', to: '/plan/sign-in' }}
          >
            For the faction leader: recruit your side, build platoons and squads, write the OPORD and
            SOP, map your side inside the AO, plan the radio nets.
          </ProductCard>
        </div>
        <div className="md:hidden">
          <ProductCard
            mark={<MapIcon size={18} className="text-link" />}
            title="BLUFOR Planning"
            where="Web · before the event"
            more={{ label: 'See more', to: '/plan/sign-in' }}
          >
            Plan your side: recruiting, units, OPORD, map, radio.
          </ProductCard>
        </div>

        <div className="hidden md:block">
          <ProductCard
            mark={<BluforMark size={18} />}
            title="BLUFOR Tracking"
            where="iPhone · Android · web · on game day"
            points={['Works offline', 'For everyone in the field']}
            more={{ label: 'See Tracking', to: '/airsoft/' }}
          >
            Live map of your side, squads, orders and reports. Download the event map once; it works
            with no signal.
          </ProductCard>
        </div>
        <div className="md:hidden">
          <ProductCard
            mark={<BluforMark size={18} />}
            title="BLUFOR Tracking"
            where="Phone · on game day"
            more={{ label: 'See more', to: '/airsoft/' }}
          >
            Live map of your side, squads, orders. Works offline.
          </ProductCard>
        </div>
      </section>

      {/* ── The real product (#1085, Review 2 Minor 26) ─────────────────────────────────── */}
      {/* A screenshot of the real overview, taken by the screenshot harness (`pnpm shots E01`) from
        * the dev seed, not drawn. It is served by Planning itself from /plan/landing/, because the
        * CSP allows one extra image host (the tile host) and nothing else.
        *
        * The Tracking half of the pair (G08, the iPhone screen) is NOT here: that screen lives in
        * the Tracking app, and a picture of a screen this repo cannot run would be a mock-up.
        *
        * width and height are the file's own, so the page does not jump when the image arrives. */}
      <section data-testid="landing-product" className="flex flex-col gap-4">
        <h2 className="m-0 text-[26px] font-bold">What it looks like</h2>
        <figure className="m-0 flex flex-col gap-3">
          <img
            src="/plan/landing/overview-1440.png"
            width={1440}
            height={901}
            loading="lazy"
            alt="BLUFOR Planning overview for Task Force Raven: players signed up, players in a squad, change requests, and what is ready to send."
            className="h-auto w-full rounded-[14px] border border-line"
          />
          <figcaption className="text-[14px] text-muted">
            Your side&rsquo;s overview: who signed up, who is in a squad, and what is left to do
            before you send.
          </figcaption>
        </figure>
      </section>

      {/* ── How it fits together ─────────────────────────────────────────────────────────── */}
      <section className="flex flex-col gap-5">
        <h2 className="m-0 text-[26px] font-bold">How it fits together</h2>

        <ol className="m-0 hidden list-none grid-cols-3 gap-4 p-0 md:grid">
          {[
            { n: 1, t: 'Plan', d: 'Type in the event, upload the ticket export or paste names from Facebook, build units, brief, draw your map.', tag: 'PLANNING', tone: 'text-link' },
            { n: 2, t: 'Send to Tracking', d: "Send your side's game: roster, units, map, briefing and a join link. Only your side.", tag: 'PLANNING → TRACKING', tone: 'text-lime' },
            { n: 3, t: 'Play', d: 'Players download the map at home, sign in with their account, and play. Leaders see their side live.', tag: 'TRACKING', tone: 'text-ok' },
          ].map((s) => (
            <li key={s.n}>
              <Card className="flex h-full flex-col gap-3 p-5">
                <div className="flex items-center gap-3">
                  <span className="flex h-7 w-7 items-center justify-center rounded-full bg-raised text-[13px] font-bold" aria-hidden>
                    {s.n}
                  </span>
                  <span className="text-[17px] font-semibold">{s.t}</span>
                </div>
                <p className="m-0 text-[14px] text-muted">{s.d}</p>
                <span className={`mt-auto text-[11.5px] font-bold tracking-[0.08em] ${s.tone}`}>{s.tag}</span>
              </Card>
            </li>
          ))}
        </ol>

        <ol className="m-0 flex list-none flex-col gap-4 p-0 md:hidden">
          {[
            { n: 1, t: 'Plan', d: 'Recruit, units, briefing, map.' },
            { n: 2, t: 'Send', d: "Your side's game in Tracking." },
            { n: 3, t: 'Play', d: 'Download the map, join, play.' },
          ].map((s) => (
            <li key={s.n} className="flex items-start gap-3">
              <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-raised text-[13px] font-bold" aria-hidden>
                {s.n}
              </span>
              <span className="flex flex-col">
                <span className="text-[15px] font-semibold">{s.t}</span>
                <span className="text-[14px] text-muted">{s.d}</span>
              </span>
            </li>
          ))}
        </ol>
      </section>

      {/* ── What Planning does: M01 only. M02 does not carry this section at all. ────────── */}
      <section className="hidden flex-col gap-5 md:flex">
        <h2 className="m-0 text-[26px] font-bold">What Planning does</h2>
        <div className="grid gap-x-8 gap-y-7 md:grid-cols-3">
          {[
            { icon: <Users size={18} />, t: 'Recruiting', d: 'Upload the ticket export (Excel or CSV), paste names, or share a link in your Facebook group. Your cap, your waitlist.' },
            { icon: <Layers size={18} />, t: 'Units', d: 'Drag players into squads. Team-mates stay together. Unit leaders see it read-only.' },
            { icon: <MapIcon size={18} />, t: 'Briefing', d: 'OPORD, comms, SOP; for everyone on your side or leaders only. OPFOR never sees it.' },
            { icon: <MapIcon size={18} />, t: 'Map', d: "Draw your AO on Satellite with the event's PDF map underneath, then your points and zones." },
            { icon: <Radio size={18} />, t: 'Radio', d: 'Nets per unit on legal channels, conflict checks, change log, CHIRP export.' },
            { icon: <Send size={18} />, t: 'Send to Tracking', d: "Your side's game, then updates after the send: moves, drops, a new start time." },
          ].map((f) => (
            <div key={f.t} className="flex flex-col gap-2">
              <span className="flex h-9 w-9 items-center justify-center rounded-[10px] bg-raised" aria-hidden>
                {f.icon}
              </span>
              <h3 className="m-0 text-[15px] font-semibold">{f.t}</h3>
              <p className="m-0 text-[14px] text-muted">{f.d}</p>
            </div>
          ))}
        </div>
      </section>

      {/* ── Free during beta ─────────────────────────────────────────────────────────────── */}
      <Card className="flex flex-col gap-4 p-6 md:flex-row md:items-center md:justify-between md:p-8">
        <div className="flex flex-col gap-1">
          <h2 className="m-0 text-[22px] font-bold">Free during beta</h2>
          <p className="m-0 text-[14px] text-muted">BLUFOR Planning is in beta.</p>
        </div>
        <Link to="/sign-in" className={buttonClass('primary', 'hidden md:inline-flex')}>
          Plan my side, free
        </Link>
        <Link to="/sign-in" className="font-semibold no-underline md:hidden">
          Start planning →
        </Link>
      </Card>

      {/* M02 puts the small-fields line here, below the beta panel, rather than beside the lead. */}
        <SmallFields className="m-0 -mt-8 text-[14px] md:hidden" />
      </main>

      {/* The board's footer. The links are real pages or they are not here: an M1 board that links
        * to a screen M1 does not ship is the failure this issue's link check exists to catch. */}
      <footer className="mt-6 border-t border-line">
        <div className="mx-auto flex max-w-[1180px] flex-col gap-3 px-4 py-6 text-[13.5px] md:flex-row md:items-center">
          <span className="flex items-center gap-2.5">
            <BluforMark size={20} />
            <span className="font-semibold">BLUFOR · Planning · Tracking</span>
          </span>
          <span className="flex flex-wrap items-center gap-x-2 text-muted md:ml-auto">
            {/* Privacy and Terms are the BLUFOR account's existing policies, linked absolutely
              * because they live on the marketing site rather than in this app. Verified 200, no
              * redirect, before shipping them to strangers.
              *
              * Docs is on the board and is NOT here: M1 ships no docs site, and the board's own
              * link check is about not sending somebody into a wall. */}
            <a href="https://hexception.com/apps/blufor/privacy" className="no-underline">Privacy</a>
            <span aria-hidden>·</span>
            <a href="https://hexception.com/apps/blufor/terms" className="no-underline">Terms</a>
            <span aria-hidden>·</span>
            {/* NOT /plan/help: that page lives behind the session, so a stranger following it from
              * the landing page is bounced to sign-in. A support link that demands an account first
              * is a support link for people who do not need support. */}
            <a href="mailto:support@hexception.com?subject=BLUFOR%20Planning" className="no-underline">Support</a>
            <span aria-hidden>·</span>
            <span>© 2026 Hexception</span>
          </span>
        </div>
      </footer>
    </>
  )
}
