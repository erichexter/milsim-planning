import { describe, expect, it } from 'vitest'
import { formatDates, initials, safeNext } from '../utils'

describe('safeNext (no open redirect after sign-in)', () => {
  it.each([
    ['/plans', '/plans'],
    ['/settings/account?x=1', '/settings/account?x=1'],
    ['//evil.example', '/plans'],
    ['/\\evil.example', '/plans'],
    ['https://evil.example', '/plans'],
    ['javascript:alert(1)', '/plans'],
    ['', '/plans'],
    [null, '/plans'],
  ])('%s → %s', (input, expected) => expect(safeNext(input)).toBe(expected))
})

describe('formatDates', () => {
  it('formats one event weekend like the boards', () => {
    expect(formatDates('2026-12-12', '2026-12-13')).toBe('Dec 12–13, 2026')
    expect(formatDates('2026-12-31', '2027-01-01')).toBe('Dec 31, 2026 – Jan 1, 2027')
    expect(formatDates(null, null)).toBe('Dates not set')
  })
})

describe('initials', () => {
  it('uses the name, else the email', () => {
    expect(initials('Chris Tan', 'ctan@example.com')).toBe('CT')
    expect(initials(null, 'jo.park@example.com')).toBe('JP')
  })
})
