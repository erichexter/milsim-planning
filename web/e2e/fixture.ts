import { readFileSync } from 'node:fs'

/* THE ONE FIXTURE (#985).
 *
 * Task Force Raven, read from fixtures/raven.json — the same file the API dev seed embeds and the
 * fake Tracking server loads at start.
 *
 * Before this the two identities were written out in five places across three languages, and
 * nothing checked that they agreed. The failure that costs time is not a mismatch that breaks
 * loudly: it is a password changed in one place, which surfaces as a sign-in test failing with
 * "That password does not match" and no hint that the test is right and the fixture is wrong.
 */

type FixtureAccount = {
  key: string
  id: string
  email: string
  password: string
  displayName: string
  callsign: string
  role: string
}

type Fixture = {
  accounts: FixtureAccount[]
  plans: { key: string; id: string; sideName: string; shortName: string }[]
}

const fixture = JSON.parse(
  readFileSync(new URL('../../fixtures/raven.json', import.meta.url), 'utf8'),
) as Fixture

if (!fixture.accounts?.length) {
  throw new Error('fixtures/raven.json has no accounts; every sign-in in these specs would fail for the wrong reason')
}

/** The account with this key, or a failure naming it — never a silent undefined. */
export function account(key: string): FixtureAccount {
  const found = fixture.accounts.find((a) => a.key === key)
  if (!found) throw new Error(`fixtures/raven.json has no account '${key}'`)
  return found
}

/** Signs in for most screens. */
export const BARON = account('BARON')

/** Kept clear of the sign-in screens, so a test that deliberately locks an account strands nobody. */
export const ATLAS = account('ATLAS')

/** A unit leader (squad leader), not staff. Signs in to shoot E03: the no-access card on an edit route. */
export const VIPER = account('VIPER')

/** A plain player in 1-1 Viper, with no staff role and no unit role. Signs in to shoot the player boards (#1047). */
export const SHADE = account('SHADE')
