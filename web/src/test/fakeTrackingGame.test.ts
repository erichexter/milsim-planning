import { describe, expect, it } from 'vitest'
// @ts-expect-error the fake Tracking is plain JavaScript with no types
import { FIELD_MOVE, PLATOON, gameMembers } from '../../../tools/fake-tracking/game.mjs'

/**
 * The fake Tracking must hold one player in a unit that is neither the plan's nor the saved record's, or the G06
 * screenshot cannot show the amber "moved in Tracking" row (#1219). The names below are the dev seed's
 * (Data/DevSeed.cs, DevGameDayController.SeedChanges): the plan has Al Diaz in 1-1 Viper, the saved record has
 * him in 1-2 Dagger (the first other unit), so Tracking must have him somewhere else.
 */
describe('fake Tracking game, the G06 field move (#1219)', () => {
  const unitOf = (email: string) => gameMembers().find((m: { email: string }) => m.email === email)?.unit

  it('holds Al Diaz in a unit that is neither where the plan nor the last send put him', () => {
    const planWants = `${PLATOON}/1-1 Viper`
    const lastSendHad = `${PLATOON}/1-2 Dagger`
    const there = unitOf(FIELD_MOVE.email)
    expect(there).toBeTruthy()
    expect(there).not.toBe(planWants)
    expect(there).not.toBe(lastSendHad)
  })

  it('CONTROL: the other four members keep no unit, as the G05 board expects', () => {
    const others = gameMembers().filter((m: { email: string }) => m.email !== FIELD_MOVE.email)
    expect(others).toHaveLength(4)
    expect(others.every((m: { unit: string | null }) => m.unit === null)).toBe(true)
  })
})
