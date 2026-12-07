import { describe, expect, it } from 'vitest'
import { MAX_SEGMENTS, facebookCopy, groupTextCopy, plainForSms, smsSize } from '@/lib/announceCopy'

const LINK = 'https://blufor.hexception.com/plan/plans/0b6f2c1e'
const src = (subject: string, body: string) => ({ subject, body, sideName: 'Task Force Raven', link: LINK })

describe('smsSize', () => {
  it('counts GSM-7 against 160, then 153 a part', () => {
    expect(smsSize('a'.repeat(160))).toEqual({ encoding: 'gsm7', units: 160, segments: 1 })
    expect(smsSize('a'.repeat(161)).segments).toBe(2)
    expect(smsSize('a'.repeat(306)).segments).toBe(2)
    expect(smsSize('a'.repeat(307)).segments).toBe(3)
  })

  it('counts an extension character as two', () => {
    expect(smsSize('€'.repeat(80))).toEqual({ encoding: 'gsm7', units: 160, segments: 1 })
    expect(smsSize('€'.repeat(81)).segments).toBe(2)
  })

  it('drops to UCS-2 for one character outside the alphabet', () => {
    expect(smsSize('a'.repeat(69) + '—')).toEqual({ encoding: 'ucs2', units: 70, segments: 1 })
    expect(smsSize('a'.repeat(70) + '—').segments).toBe(2)
    expect(smsSize('a'.repeat(140) + '🙂').segments).toBe(3) // an emoji is two code units
  })
})

describe('plainForSms', () => {
  it('swaps the typographic characters that a paste brings in', () => {
    expect(plainForSms('“Gate” — 06:30… it’s on')).toBe('"Gate" - 06:30... it\'s on')
    expect(smsSize(plainForSms('“Gate” — 06:30… it’s on')).encoding).toBe('gsm7')
  })
})

describe('facebookCopy', () => {
  it('carries the whole message, the side and the link, and nothing else', () => {
    const text = facebookCopy(src('Gate moves to 06:30', 'Raven forms up at FOB North at 08:15.\n\n- BARON'))
    expect(text).toBe(`Gate moves to 06:30\n\nRaven forms up at FOB North at 08:15.\n\n- BARON\n\n- Task Force Raven\n${LINK}`)
  })
})

describe('groupTextCopy', () => {
  it('keeps a short message whole, in one line plus the link', () => {
    const c = groupTextCopy(src('Gate moves to 06:30', 'Game start does not change.\nForm up 08:15.'))
    expect(c.text).toBe(`Gate moves to 06:30: Game start does not change. Form up 08:15.\n${LINK}`)
    expect(c.shortened).toBe(false)
    expect(c.longer).toBe(false)
    expect(c.size.segments).toBe(1)
  })

  it('cuts a long message at a word to fit two texts, and points to the rest', () => {
    const body = Array.from({ length: 120 }, (_, i) => `word${i}`).join(' ')
    const c = groupTextCopy(src('Night op kit list', body))
    expect(c.shortened).toBe(true)
    expect(c.longer).toBe(false)
    expect(c.size.segments).toBeLessThanOrEqual(MAX_SEGMENTS)
    expect(c.text.endsWith(`... More: ${LINK}`)).toBe(true)
    expect(c.text).toMatch(/word\d+\.\.\. More/) // cut after a whole word
  })

  it('stays in GSM-7 when the leader typed curly quotes and dashes', () => {
    const c = groupTextCopy(src('“Gate” moves', 'It’s 06:30 — not 07:00.'))
    expect(c.size.encoding).toBe('gsm7')
  })

  it('marks it longer when even the subject and the link do not fit', () => {
    const c = groupTextCopy(src('S'.repeat(400), 'body'))
    expect(c.longer).toBe(true)
    expect(c.size.segments).toBeGreaterThan(MAX_SEGMENTS)
  })
})
