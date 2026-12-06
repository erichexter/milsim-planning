import { describe, expect, it } from 'vitest'
import { EMPTY_DRAFT, FIELD_MAX, apiTime, normalizeSiteUrl, validateDraft, type PlanDraft } from '@/lib/planDraft'
import { guessZone, zoneLabel } from '@/lib/timezone'

const GOOD: PlanDraft = {
  ...EMPTY_DRAFT,
  eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-12-12',
  startsAtTime: '09:00',
  endsOn: '2099-12-13',
  endsAtTime: '13:00',
  fieldName: 'Kestrel Ranch, Dripping Springs, TX',
}

describe('C01 validation (#993)', () => {
  it('accepts the board\'s own example', () => {
    // The control. Without it, a rule that refuses everything would pass every test below.
    expect(validateDraft(GOOD)).toEqual({})
  })

  it('requires the event name, the start and the field', () => {
    const e = validateDraft(EMPTY_DRAFT)
    expect(e.eventName).toBeTruthy()
    expect(e.startsOn).toBeTruthy()
    expect(e.fieldName).toBeTruthy()
  })

  it('does not require the end, the times, the gate or the website', () => {
    const e = validateDraft({ ...GOOD, endsOn: '', endsAtTime: '', startsAtTime: '', gateOpensAtTime: '', eventSiteUrl: '' })
    expect(e).toEqual({})
  })

  it('refuses an end date before the start', () => {
    expect(validateDraft({ ...GOOD, endsOn: '2099-12-11' }).endsOn).toBeTruthy()
  })

  it('refuses a one-day game that ends before it starts', () => {
    // What a date-only check waves through, and most games are one day.
    const e = validateDraft({ ...GOOD, endsOn: '2099-12-12', startsAtTime: '13:00', endsAtTime: '09:00' })
    expect(e.endsAtTime).toBeTruthy()
  })

  it('accepts a one-day game with sensible times', () => {
    const e = validateDraft({ ...GOOD, endsOn: '2099-12-12', startsAtTime: '09:00', endsAtTime: '17:00' })
    expect(e).toEqual({})
  })

  it(`refuses a field over ${FIELD_MAX} characters and accepts exactly ${FIELD_MAX}`, () => {
    // Tracking caps a location at 200. Both sides of the boundary, so an off-by-one shows up.
    expect(validateDraft({ ...GOOD, fieldName: 'x'.repeat(FIELD_MAX + 1) }).fieldName).toBeTruthy()
    expect(validateDraft({ ...GOOD, fieldName: 'x'.repeat(FIELD_MAX) }).fieldName).toBeUndefined()
  })

  it('accepts a website with no scheme, and refuses something that is not an address', () => {
    expect(validateDraft({ ...GOOD, eventSiteUrl: 'kestrelranch.example/x' }).eventSiteUrl).toBeUndefined()
    expect(validateDraft({ ...GOOD, eventSiteUrl: 'not a website' }).eventSiteUrl).toBeTruthy()
  })
})

describe('what gets sent to the API', () => {
  it('adds a scheme to a bare host', () => {
    expect(normalizeSiteUrl('kestrelranch.example/x')).toBe('https://kestrelranch.example/x')
    expect(normalizeSiteUrl('http://x.example')).toBe('http://x.example')
    expect(normalizeSiteUrl('   ')).toBeNull()
  })

  it('sends times as HH:MM:SS, because the API takes seconds', () => {
    expect(apiTime('09:00')).toBe('09:00:00')
    expect(apiTime('')).toBeNull()
  })
})

describe('the time zone guess (#993, C01)', () => {
  it('reads the state from the end of the field, as the board writes it', () => {
    const g = guessZone('Kestrel Ranch, Dripping Springs, TX')
    expect(g.id).toBe('America/Chicago')
    expect(zoneLabel(g.id)).toBe('Central')
    expect(g.fromField).toBe(true)
  })

  it('handles the other zones', () => {
    expect(guessZone('Somewhere, CA').id).toBe('America/Los_Angeles')
    expect(guessZone('Somewhere, NY').id).toBe('America/New_York')
    expect(guessZone('Somewhere, AZ').id).toBe('America/Phoenix')
  })

  it('takes the LAST two-letter token, because that is where the state sits', () => {
    // "MT Pleasant, SC" must be South Carolina, not Montana.
    expect(guessZone('MT Pleasant, SC').id).toBe('America/New_York')
  })

  it('falls back to the browser zone and says the guess did not come from the field', () => {
    const g = guessZone('Kestrel Ranch', 'America/Denver')
    expect(g.id).toBe('America/Denver')
    expect(g.fromField).toBe(false)
  })
})
