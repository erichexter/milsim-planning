import { describe, expect, it } from 'vitest'
import { eventLine, waiverLabel } from '@/lib/fieldEvents'
import type { FieldEvent } from '@/lib/api'

const ev = (over: Partial<FieldEvent>): FieldEvent => ({
  planId: 'p', eventName: 'Winter Op', startsOn: '2027-01-16', status: 'signUpOpen', players: 96, cap: 120, canOpen: true, ...over,
})

describe('eventLine (K00)', () => {
  it('writes an open event as the board does', () => {
    expect(eventLine(ev({}))).toBe('Sat Jan 16 · sign-up open · 96 of 120')
  })
  it('writes a past event with its year and a head count', () => {
    expect(eventLine(ev({ startsOn: '2026-01-17', status: 'ended', players: 104 }))).toBe('Sat Jan 17, 2026 · 104 players · ended')
  })
  it('counts players when there is no cap', () => {
    expect(eventLine(ev({ cap: null, players: 1 }))).toBe('Sat Jan 16 · sign-up open · 1 player')
  })
})

describe('waiverLabel', () => {
  it('drops the scheme', () => {
    expect(waiverLabel('https://cedarhill.example/waiver')).toBe('cedarhill.example/waiver')
  })
})
