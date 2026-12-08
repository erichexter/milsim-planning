import { describe, expect, it } from 'vitest'
import { eventIdParam, heroLine, isFull, keepDetails, openLine, placesLines, signUpBody, takeDetails } from '../signUp'

describe('K03 sign-up helpers (#1090)', () => {
  it('writes the hero line and the chip as the board does', () => {
    expect(heroLine({ startsOn: '2027-01-16', startsAtTime: '10:00:00', endsAtTime: '15:00:00', fieldName: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }))
      .toBe('Sat, Jan 16, 2027 · 10:00 – 15:00 · Cedar Hill Airsoft, Bastrop, TX')
    expect(heroLine({ startsOn: '2027-01-16', startsAtTime: null, endsAtTime: null, fieldName: null, location: null })).toBe('Sat, Jan 16, 2027')
    expect(openLine({ isOpen: true, closesOn: '2027-01-15' })).toBe('Sign-up open until Jan 15')
    expect(openLine({ isOpen: false, closesOn: '2027-01-15' })).toBe('Sign-up closed')
  })

  it('counts places, and calls a side with no place left full', () => {
    expect(placesLines({ name: 'BLUFOR', color: null, cap: 60, taken: 48 })).toEqual({ taken: '48 of 60 taken', left: '12 places left', percent: 80 })
    expect(placesLines({ name: 'OPFOR', color: null, cap: 60, taken: 60 }).left).toBe('Full')
    expect(placesLines({ name: 'OPFOR', color: null, cap: null, taken: 7 })).toEqual({ taken: '7 signed up', left: null, percent: 0 })
    expect(isFull([{ name: 'A', color: null, cap: 1, taken: 1 }, { name: 'B', color: null, cap: 1, taken: 1 }])).toBe(true)
    expect(isFull([{ name: 'A', color: null, cap: 1, taken: 1 }, { name: 'B', color: null, cap: null, taken: 9 }])).toBe(false)
  })

  it('sends only the questions the organizer asks, trimmed', () => {
    const d = { name: ' Dana ', callsign: ' VIPER ', team: 'x', playWith: ' KITE ', emergencyContact: 'Pat' }
    expect(signUpBody(d, ['name', 'callsign', 'playWith'])).toEqual({ name: 'Dana', callsign: 'VIPER', playWith: 'KITE' })
  })

  it('keeps the details for one read only', () => {
    const store = new Map<string, string>()
    const s = { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => { store.set(k, v) }, removeItem: (k: string) => { store.delete(k) } } as unknown as Storage
    keepDetails('e1', { name: 'Dana' }, s)
    expect(takeDetails('e1', s)).toEqual({ name: 'Dana' })
    expect(takeDetails('e1', s)).toBeNull()
  })

  it('accepts only a GUID as an event id', () => {
    expect(eventIdParam('0b6f6a1e-1d2c-4c7e-9a0b-6f3e2d1c0a99')).toBe('0b6f6a1e-1d2c-4c7e-9a0b-6f3e2d1c0a99')
    expect(eventIdParam('../account')).toBeNull()
    expect(eventIdParam(null)).toBeNull()
  })
})
