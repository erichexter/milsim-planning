import { useState } from 'react'
import { BluforMark, Button, Card, Chip, Field, Input, MarkTile, Note, PasswordInput } from '@/components/ui'
import { CodeInput } from '@/components/CodeInput'

/* The DS2 component gallery (#976), and the surface the screenshot harness shoots.
 *
 * WHAT IS HERE IS WHAT M0 HAS. The DS2 board also draws a faction sidebar, a roster table, a squad
 * card and a wizard. None of those exist yet, and none of them can: they are views onto plans,
 * platoons and squads that the later issues introduce (#978, #985 and the ones they block). Drawing
 * them here from the board would mean shipping UI with nothing behind it, in the issue that owns
 * the shell rather than the issue that owns the feature -- and a gallery of components that do not
 * exist is worse than no gallery, because the screenshots would look like progress.
 *
 * So this shows the shell's real vocabulary, every variant and tone, which is what reviewers need
 * to compare against the board today. It grows as the components do.
 *
 * Signed-in pages live behind the session; this one does not, deliberately. A gallery that needs
 * an account cannot be shot by the harness before sign-in works, which is exactly when a token
 * regression is most likely to land.
 */

function Row({ title, note, children }: { title: string; note?: string; children: React.ReactNode }) {
  return (
    <section className="flex flex-col gap-3">
      <div className="flex flex-col gap-1">
        <h2 className="m-0 text-[17px] font-semibold">{title}</h2>
        {note && <p className="m-0 text-[13px] text-muted">{note}</p>}
      </div>
      <div className="flex flex-wrap items-start gap-3">{children}</div>
    </section>
  )
}

export function GalleryPage() {
  const [code, setCode] = useState('')

  return (
    <main className="mx-auto flex max-w-[1100px] flex-col gap-10 px-4 py-8" data-testid="gallery">
      <header className="flex flex-col gap-2">
        <div className="flex items-center gap-3">
          <BluforMark size={26} />
          <h1 className="m-0 text-[26px] font-semibold">DS2 components</h1>
        </div>
        <p className="m-0 max-w-[65ch] text-[14.5px] text-muted">
          Every control the shell has today, in every variant. Compare against the DS2 board at 1440 and
          390 wide. Components the board shows for rosters and squads arrive with the issues that build
          them.
        </p>
      </header>

      <Row title="Buttons" note="Primary, ghost, danger; each also disabled, and full width.">
        <Button>Save changes</Button>
        <Button variant="ghost">Cancel</Button>
        <Button variant="danger">Remove player</Button>
        <Button disabled>Save changes</Button>
        <Button variant="ghost" disabled>
          Cancel
        </Button>
        <Button variant="danger" disabled>
          Remove player
        </Button>
      </Row>

      <Row title="Inputs" note="Normal, invalid, monospace, disabled, and the password field with its reveal.">
        <div className="flex w-full max-w-[520px] flex-col gap-4">
          <Field label="Email" htmlFor="g-email" hint="The address the invitation went to.">
            <Input id="g-email" defaultValue="ctan@example.com" />
          </Field>
          <Field label="Callsign" htmlFor="g-bad" error="Pick a callsign that is not already taken.">
            <Input id="g-bad" defaultValue="Baron" invalid />
          </Field>
          <Field label="Plan code" htmlFor="g-mono" hint="Monospace, because these get read aloud.">
            <Input id="g-mono" defaultValue="RVN-4417" mono />
          </Field>
          <Field label="Password" htmlFor="g-pw">
            <PasswordInput id="g-pw" defaultValue="raven-baron-2026" />
          </Field>
          <Field label="Locked" htmlFor="g-dis" hint="Disabled, for a field the account may not change.">
            <Input id="g-dis" defaultValue="BLUFOR" disabled />
          </Field>
        </div>
      </Row>

      <Row title="Notes" note="All three tones. Each carries its own icon, so tone is never the only signal.">
        <div className="flex w-full max-w-[640px] flex-col gap-3">
          <Note tone="info">The plan is still a draft. Players cannot see it yet.</Note>
          <Note tone="warn">Two players have no squad. They will not appear on the field board.</Note>
          <Note tone="error">That password does not match the account for ctan@example.com.</Note>
        </div>
      </Row>

      <Row title="Chips" note="Every tone, as used for status on rosters and plans.">
        <Chip>Draft</Chip>
        <Chip tone="blue">Invited</Chip>
        <Chip tone="teal">BLUFOR</Chip>
        <Chip tone="green">Confirmed</Chip>
        <Chip tone="amber">No squad</Chip>
        <Chip tone="red">Declined</Chip>
      </Row>

      <Row title="Panels and marks">
        <Card className="max-w-[320px] p-4">
          <h3 className="m-0 text-[15px] font-semibold">Raven 4417</h3>
          <p className="m-0 mt-1 text-[13px] text-muted">18 players · 3 squads · Sat 14 Mar</p>
        </Card>
        <MarkTile />
        <div className="flex items-center gap-2 rounded-[10px] border border-line bg-panel px-3 py-2">
          <BluforMark />
          <span className="text-[14.5px] font-semibold">BLUFOR</span>
        </div>
      </Row>

      <Row title="Code input" note="The six-digit email code: one field per digit, plus invalid and disabled.">
        <div className="flex flex-col gap-4">
          <CodeInput value={code} onChange={setCode} />
          <CodeInput value="483" onChange={() => {}} invalid />
          <CodeInput value="124816" onChange={() => {}} disabled />
        </div>
      </Row>

      {/* NOT HERE: the offline banner. It takes no props and renders null while the browser is
        * online, so a gallery can only show it by faking navigator.onLine -- or by copying its
        * markup, which would then drift from the real thing and still screenshot green. It is shot
        * where it can be shot truthfully: the X01 case in e2e/screens.spec.ts puts the context
        * offline and photographs the real component. */}
    </main>
  )
}
