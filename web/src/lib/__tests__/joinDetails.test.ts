import { describe, expect, it } from 'vitest'
import { keepJoinDetails, takeJoinDetails } from '@/lib/joinDetails'

class Mem implements Storage {
  private m = new Map<string, string>()
  get length() { return this.m.size }
  clear() { this.m.clear() }
  getItem(k: string) { return this.m.get(k) ?? null }
  key(i: number) { return [...this.m.keys()][i] ?? null }
  removeItem(k: string) { this.m.delete(k) }
  setItem(k: string, v: string) { this.m.set(k, v) }
}
const blocked = { getItem: () => { throw new Error('blocked') }, setItem: () => { throw new Error('blocked') }, removeItem: () => { throw new Error('blocked') } } as unknown as Storage
const D = { name: 'Wolf Foxtrot', callsign: 'WFOX', team: 'Foxtrot Rangers' }

describe('the join details wait in the tab for the confirm page (#1382)', () => {
  it('gives them back once, for the same link only', () => {
    const s = new Mem()
    keepJoinDetails('raven', D, s)
    expect(takeJoinDetails('other-side', s)).toBeNull()
    expect(takeJoinDetails('raven', s)).toEqual(D)
    expect(takeJoinDetails('raven', s)).toBeNull()
  })

  it('survives blocked storage and junk without throwing', () => {
    expect(() => { keepJoinDetails('raven', D, blocked) }).not.toThrow()
    expect(takeJoinDetails('raven', blocked)).toBeNull()
    const s = new Mem()
    s.setItem('blufor.join.raven', '{not json')
    expect(takeJoinDetails('raven', s)).toBeNull()
    s.setItem('blufor.join.raven', JSON.stringify({ name: 7, callsign: 'X' }))
    expect(takeJoinDetails('raven', s)).toEqual({ name: '', callsign: 'X', team: '' })
  })
})
