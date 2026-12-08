import { describe, expect, it } from 'vitest'
import { briefingLine, daysToGo, eventLine, eventSubtitle, friendsLine, hoursLine, keptRows, mapLine, nextName, radioLine, sameWeekdayNextYear, sendLine, sourceLabel, waiverLabel, walkUpsExpected } from '@/lib/fieldEvents'
import type { FieldEvent, FieldEventSource } from '@/lib/api'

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

const src: FieldEventSource = {
  id: 's', name: 'Cedar Hill Winter Op', startsOn: '2026-01-17', startsAtTime: '10:00:00', endsAtTime: '15:00:00',
  timeZone: 'America/Chicago', players: 104, sides: [{ name: 'BLUFOR', cap: 60 }, { name: 'OPFOR', cap: 60 }],
  questions: ['name', 'callsign', 'playWith', 'emergencyContact'], suggestedName: 'Cedar Hill Winter Op',
}

describe('K01 copy last year (#1088)', () => {
  it('labels last year as the board does', () => {
    expect(sourceLabel(src)).toBe('Cedar Hill Winter Op · Sat Jan 17, 2026 · 104 players')
  })
  it('moves the date to the same weekday next year', () => {
    expect(sameWeekdayNextYear('2026-01-17')).toBe('2027-01-16')
    expect(sameWeekdayNextYear('2027-12-31')).toBe('2028-12-29')
  })
  it('writes the hours without seconds', () => {
    expect(hoursLine('10:00:00', '15:00:00')).toBe('10:00 – 15:00')
    expect(hoursLine(null, '15:00:00')).toBeNull()
  })
  it('writes the kept rows as the board does', () => {
    const rows = keptRows(src, { map: { boundary: { coordinates: [] }, points: 6, basemap: 'Satellite' }, fpsLimits: 'AEG 400', eyeProtection: null, waiverUrl: 'https://x' })
    expect(rows.map((r) => r.detail)).toEqual([
      'from the field page: AO, FPS limits, waiver link',
      'BLUFOR and OPFOR, 60 places each, you assign or auto-balance',
      "last year's text; dates updated for you",
      'name, callsign, play-with, emergency contact',
    ])
  })
  it('does not claim equal places when the caps differ', () => {
    const rows = keptRows({ ...src, sides: [{ name: 'BLUFOR', cap: 60 }, { name: 'OPFOR', cap: null }] }, { map: null, fpsLimits: null, eyeProtection: null, waiverUrl: null })
    expect(rows[1].detail).toBe('BLUFOR and OPFOR, you assign or auto-balance')
    expect(rows[0].detail).toBe('from the field page')
  })
})

describe('nextName (K01)', () => {
  it('moves the year, or adds one', () => {
    expect(nextName('Winter Op 2026', '2026', '2027')).toBe('Winter Op 2027')
    expect(nextName('Cedar Hill Winter Op', '2026', '2027')).toBe('Cedar Hill Winter Op 2027')
    expect(nextName('Op 12026', '2026', '2027')).toBe('Op 12026 2027')
  })
})

/* ── K02, the event page (#1089) ───────────────────────────────────────────────────────────── */

describe('K02 lines', () => {
  it('counts the days to the event from today, never below zero', () => {
    expect(daysToGo('2027-01-16', new Date(2026, 11, 5))).toBe(42)
    expect(daysToGo('2027-01-16', new Date(2027, 0, 17))).toBe(0)
  })
  it('expects last year and ten percent of walk-ups, as the board does', () => {
    expect(walkUpsExpected(18)).toBe(20)
    expect(walkUpsExpected(0)).toBe(0)
  })
  it('writes the subtitle from what the event has', () => {
    const sides = [{}, {}] as never[]
    expect(eventSubtitle({ copiedFrom: 'Winter Op 2026', imported: 58, sides })).toBe('Copied from Winter Op 2026 · 58 imported from your ticket export · 2 sides')
    expect(eventSubtitle({ copiedFrom: null, imported: 0, sides })).toBe('2 sides')
  })
  it('says pairs when every moved group is two, groups otherwise, and nothing moved before a balance', () => {
    const lead = 'Friends who asked to play together stay in one squad.'
    expect(friendsLine({ moved: 4, pairs: true }, 0)).toBe(`${lead} 4 pairs moved to keep them together.`)
    expect(friendsLine({ moved: 1, pairs: false }, 0)).toBe(`${lead} 1 group moved to keep them together.`)
    expect(friendsLine(null, 3)).toBe(`${lead} 3 players are not in a squad yet. Auto-balance places them.`)
    expect(friendsLine(null, 0)).toBe(lead)
  })
  it('writes the cards as the board does', () => {
    expect(briefingLine({ sections: 2, published: 0, copied: true })).toBe("One page · last year's text, dates updated · not published")
    expect(mapLine('Cedar Hill Airsoft', { hasAo: true, points: 6 })).toBe('Cedar Hill Airsoft AO and 6 points')
    expect(radioLine(0)).toBe('Optional · not set')
    expect(sendLine([{ name: 'BLUFOR', send: 'notSent' }, { name: 'OPFOR', send: 'notSent' }])).toBe('Two games, BLUFOR and OPFOR, the evening before')
    expect(sendLine([{ name: 'BLUFOR', send: 'inTracking' }, { name: 'OPFOR', send: 'scheduled' }])).toBe('BLUFOR in Tracking · OPFOR scheduled')
  })
})
